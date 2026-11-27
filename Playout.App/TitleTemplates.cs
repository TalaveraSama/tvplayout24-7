using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using IOPath = System.IO.Path;

namespace Playout;

/// <summary>
/// Carga plantillas de rótulo externas y las convierte en una imagen con el texto actual.
/// Soporta escenas de OBS (.json: texto, imagen, color) y títulos de vMix (.xaml/.gtzip: XAML de WPF).
/// No soporta animaciones, efectos ni navegadores: se avisa en la interfaz.
/// </summary>
public static class TitleTemplates
{
    public const int CanvasWidth = 1920;
    public const int CanvasHeight = 1080;

    public static BitmapSource? Render(string path, string title, string line, int width, int height, out string? error, IReadOnlyDictionary<string, string>? mapping = null)
    {
        error = null;
        try
        {
            if (!File.Exists(path))
            {
                error = "No existe la plantilla.";
                return null;
            }
            var extension = IOPath.GetExtension(path).ToLowerInvariant();
            FrameworkElement element = extension switch
            {
                ".json" => BuildObsScene(path, title, line),
                ".gtzip" or ".zip" => BuildVmixFromArchive(path, title, line, mapping),
                ".xaml" => BuildVmixFromXaml(File.ReadAllText(path), title, line),
                _ => throw new InvalidOperationException("Formato no soportado (usa .xaml, .gtzip o .json).")
            };
            return RenderElement(element, width, height);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or XamlParseException or JsonException or NotSupportedException)
        {
            error = ex.Message;
            return null;
        }
    }

    static BitmapSource RenderElement(FrameworkElement element, int width, int height)
    {
        var viewbox = new Viewbox
        {
            Stretch = Stretch.Uniform,
            Child = element,
            Width = width,
            Height = height
        };
        viewbox.Measure(new Size(width, height));
        viewbox.Arrange(new Rect(0, 0, width, height));
        viewbox.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(viewbox);
        bitmap.Freeze();
        return bitmap;
    }

    // ---------------------------------------------------------------- vMix
    static FrameworkElement BuildVmixFromArchive(string path, string title, string line, IReadOnlyDictionary<string, string>? mapping)
    {
        var temp = IOPath.Combine(IOPath.GetTempPath(), "playout-title-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        ZipFile.ExtractToDirectory(path, temp, overwriteFiles: true);
        var document = Directory.GetFiles(temp, "document.xml", SearchOption.AllDirectories).FirstOrDefault();
        if (document is not null)
            return BuildVmixFromDocument(File.ReadAllText(document), title, line, mapping);
        var xaml = Directory.GetFiles(temp, "*.xaml", SearchOption.AllDirectories).FirstOrDefault()
                   ?? throw new InvalidOperationException("El paquete no es un título de vMix (falta document.xml o .xaml).");
        return BuildVmixFromXaml(File.ReadAllText(xaml), title, line);
    }

    static FrameworkElement BuildVmixFromXaml(string xaml, string title, string line)
    {
        var element = XamlReader.Parse(xaml) as FrameworkElement
                      ?? throw new InvalidOperationException("El XAML no produce un elemento visual.");
        var texts = new List<TextBlock>();
        CollectTexts(element, texts);
        if (texts.Count == 0)
            throw new InvalidOperationException("El título no tiene textos editables.");
        var replaced = false;
        foreach (var block in texts)
        {
            block.Text = block.Text
                .Replace("[Title]", title, StringComparison.OrdinalIgnoreCase)
                .Replace("[Description]", line, StringComparison.OrdinalIgnoreCase)
                .Replace("{{title}}", title, StringComparison.OrdinalIgnoreCase)
                .Replace("{{line}}", line, StringComparison.OrdinalIgnoreCase);
            replaced |= block.Text.Contains(title, StringComparison.Ordinal);
        }
        if (!replaced)
        {
            texts[0].Text = title;
            if (texts.Count > 1 && !string.IsNullOrWhiteSpace(line))
                texts[1].Text = line;
        }
        return element;
    }

    static void CollectTexts(DependencyObject parent, List<TextBlock> found)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is TextBlock block && !string.IsNullOrWhiteSpace(block.Text))
                found.Add(block);
            CollectTexts(child, found);
        }
    }

    public sealed record TemplateField(string Name, string Sample);

    /// <summary>Devuelve los textos editables de la plantilla (nombre del campo y texto de ejemplo).</summary>
    public static IReadOnlyList<TemplateField> Fields(string path)
    {
        try
        {
            if (!File.Exists(path))
                return [];
            var extension = IOPath.GetExtension(path).ToLowerInvariant();
            if (extension is ".gtzip" or ".zip")
            {
                using var archive = ZipFile.OpenRead(path);
                var entry = archive.Entries.FirstOrDefault(item => item.FullName.EndsWith("document.xml", StringComparison.OrdinalIgnoreCase));
                if (entry is null)
                    return [];
                using var reader = new StreamReader(entry.Open());
                return FieldsFromDocument(reader.ReadToEnd());
            }
            if (extension == ".xaml")
                return FieldsFromXaml(File.ReadAllText(path));
            return [];
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.Xml.XmlException)
        {
            return [];
        }
    }

    static IReadOnlyList<TemplateField> FieldsFromDocument(string xml)
    {
        var root = System.Xml.Linq.XDocument.Parse(xml).Root;
        if (root is null)
            return [];
        return root.Descendants("TextBlock")
            .Where(node => node.Attribute("Name") is not null)
            .Select(node => new TemplateField(
                node.Attribute("Name")!.Value,
                node.Attribute("Text")?.Value ?? ""))
            .ToList();
    }

    static IReadOnlyList<TemplateField> FieldsFromXaml(string xaml)
    {
        var root = System.Xml.Linq.XDocument.Parse(xaml).Root;
        if (root is null)
            return [];
        System.Xml.Linq.XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        return root.Descendants()
            .Where(node => node.Name.LocalName == "TextBlock")
            .Select(node => (Name: node.Attribute(x + "Name")?.Value ?? node.Attribute("Name")?.Value,
                             Sample: node.Attribute("Text")?.Value ?? ""))
            .Where(item => !string.IsNullOrWhiteSpace(item.Name))
            .Select(item => new TemplateField(item.Name!, item.Sample))
            .ToList();
    }

    static string Mapped(string? name, string current, string title, string line, IReadOnlyDictionary<string, string>? mapping)
    {
        if (name is not null && mapping is not null && mapping.TryGetValue(name, out var rule))
        {
            if (rule.StartsWith("fixed:", StringComparison.OrdinalIgnoreCase))
                return rule["fixed:".Length..];
            return rule.ToLowerInvariant() switch
            {
                "title" => title,
                "line" => line,
                "keep" => current,
                _ => current
            };
        }
        return TitleField(name, current, title, line);
    }

    // ------------------------------------------------- vMix GT (document.xml)
    static FrameworkElement BuildVmixFromDocument(string xml, string title, string line, IReadOnlyDictionary<string, string>? mapping = null)
    {
        var root = System.Xml.Linq.XDocument.Parse(xml).Root
                   ?? throw new InvalidOperationException("document.xml vacío.");
        var width = Attr(root, "Width", CanvasWidth);
        var height = Attr(root, "Height", CanvasHeight);
        var canvas = new Canvas { Width = width, Height = height, Background = Brushes.Transparent };
        foreach (var layer in root.Elements("Layer"))
        {
            var composition = layer.Element("Layer.Composition")?.Element("Composition");
            if (composition is null)
                continue;
            var inner = new Canvas
            {
                Width = Attr(composition, "Width", width),
                Height = Attr(composition, "Height", height)
            };
            foreach (var child in composition.Elements())
            {
                var element = ChildToVisual(child, title, line, mapping);
                if (element is null)
                    continue;
                var (x, y) = Location(child);
                Canvas.SetLeft(element, x);
                Canvas.SetTop(element, y);
                inner.Children.Add(element);
            }
            if (inner.Children.Count == 0)
                continue;
            var (layerX, layerY) = Location(layer);
            Canvas.SetLeft(inner, layerX);
            Canvas.SetTop(inner, layerY);
            canvas.Children.Add(inner);
        }
        return canvas;
    }

    static FrameworkElement? ChildToVisual(System.Xml.Linq.XElement node, string title, string line, IReadOnlyDictionary<string, string>? mapping = null)
    {
        var (width, height) = Dimensions(node);
        switch (node.Name.LocalName)
        {
            case "Rectangle":
            {
                var rectangle = new Rectangle
                {
                    Width = Math.Max(1, width),
                    Height = Math.Max(1, height),
                    Fill = ContainerBrush(node.Element("Rectangle.Fill")) ?? Brushes.Transparent,
                    Stroke = ContainerBrush(node.Element("Rectangle.Stroke")),
                    StrokeThickness = node.Element("Rectangle.Stroke") is null ? 0 : 1
                };
                return rectangle;
            }
            case "TextBlock":
            {
                var text = node.Attribute("Text")?.Value ?? "";
                text = Mapped(node.Attribute("Name")?.Value, text, title, line, mapping)
                    .Replace("[Title]", line, StringComparison.OrdinalIgnoreCase)
                    .Replace("[Description]", line, StringComparison.OrdinalIgnoreCase)
                    .Replace("{{title}}", title, StringComparison.OrdinalIgnoreCase)
                    .Replace("{{line}}", line, StringComparison.OrdinalIgnoreCase);
                var block = new TextBlock
                {
                    Text = text,
                    Width = Math.Max(10, width),
                    FontFamily = new FontFamily(node.Attribute("FontFamily")?.Value is { Length: > 0 } family ? family : "Segoe UI"),
                    FontSize = Attr(node, "FontSize", 40),
                    FontWeight = Weight(node.Attribute("FontWeight")?.Value),
                    Foreground = ContainerBrush(node.Element("TextBlock.Fill")) ?? Brushes.White,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = (node.Attribute("TextWordWrapping")?.Value ?? "NoWrap")
                        .Contains("Wrap", StringComparison.OrdinalIgnoreCase) ? TextWrapping.Wrap : TextWrapping.NoWrap,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Height = Math.Max(10, height)
                };
                return block;
            }
            case "Image":
            {
                var file = node.Attribute("Source")?.Value ?? node.Attribute("File")?.Value;
                if (string.IsNullOrWhiteSpace(file))
                    return null;
                return new Image { Width = Math.Max(1, width), Height = Math.Max(1, height), Stretch = Stretch.Uniform };
            }
            default:
                return null;
        }
    }

    static string TitleField(string? name, string current, string title, string line) => name?.ToLowerInvariant() switch
    {
        "name" or "nombre" => title,
        "title" or "titulo" or "título" => string.IsNullOrWhiteSpace(line) ? title : line,
        "description" or "subtitle" or "subtítulo" or "caption" or "line" => line,
        _ => current
    };

    static FontWeight Weight(string? value) => (value ?? "").ToLowerInvariant() switch
    {
        "light" or "extralight" or "thin" => FontWeights.Light,
        "bold" => FontWeights.Bold,
        "semibold" or "demibold" => FontWeights.SemiBold,
        "black" or "heavy" => FontWeights.Black,
        _ => FontWeights.Normal
    };

    static Brush? ContainerBrush(System.Xml.Linq.XElement? container)
    {
        var brush = container?.Element("Brush");
        if (brush is null)
            return null;
        var type = brush.Attribute("Type")?.Value ?? "Solid";
        if (!type.Contains("Gradient", StringComparison.OrdinalIgnoreCase))
            return Solid(brush.Attribute("Color")?.Value);
        var stops = brush.Element("Brush.Stops")?.Elements("GradientStop").ToList() ?? [];
        if (stops.Count == 0)
            return Solid(brush.Attribute("Color")?.Value);
        var gradient = new LinearGradientBrush
        {
            StartPoint = Point(brush.Attribute("StartPoint")?.Value, 0, 0),
            EndPoint = Point(brush.Attribute("EndPoint")?.Value, 1, 0)
        };
        var count = stops.Count;
        for (var index = 0; index < count; index++)
        {
            var offset = index / (double)Math.Max(1, count - 1);
            if (stops[index].Attribute("Position")?.Value is { Length: > 0 } position &&
                double.TryParse(position, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
                offset = Math.Clamp(parsed, 0, 1);
            gradient.GradientStops.Add(new GradientStop(ParseColor(stops[index].Attribute("Color")?.Value), offset));
        }
        gradient.Freeze();
        return gradient;
    }

    static Brush Solid(string? color) => new SolidColorBrush(ParseColor(color));

    static Color ParseColor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return Colors.White;
        var text = value.TrimStart('#');
        if (text.Length == 8 && uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var argb))
            return Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
        if (text.Length == 6 && uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
            return Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        return Colors.White;
    }

    static System.Windows.Point Point(string? value, double fallbackX, double fallbackY)
    {
        if (string.IsNullOrWhiteSpace(value))
            return new System.Windows.Point(fallbackX, fallbackY);
        var parts = value.Split(',');
        if (parts.Length < 2)
            return new System.Windows.Point(fallbackX, fallbackY);
        double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x);
        double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y);
        return new System.Windows.Point(x, y);
    }

    static (double X, double Y) Location(System.Xml.Linq.XElement node)
    {
        var value = node.Attribute("Location")?.Value;
        if (string.IsNullOrWhiteSpace(value))
            return (0, 0);
        var parts = value.Split(',');
        double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x);
        double.TryParse(parts.Length > 1 ? parts[1] : "0", NumberStyles.Float, CultureInfo.InvariantCulture, out var y);
        return (x, y);
    }

    static (double Width, double Height) Dimensions(System.Xml.Linq.XElement node)
    {
        var value = node.Attribute("Dimensions")?.Value;
        if (string.IsNullOrWhiteSpace(value))
            return (100, 40);
        var parts = value.Split(',');
        double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var width);
        double.TryParse(parts.Length > 1 ? parts[1] : "40", NumberStyles.Float, CultureInfo.InvariantCulture, out var height);
        return (width, height);
    }

    static double Attr(System.Xml.Linq.XElement node, string name, double fallback) =>
        double.TryParse(node.Attribute(name)?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;

    // ---------------------------------------------------------------- OBS
    static FrameworkElement BuildObsScene(string path, string title, string line)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var canvas = new Canvas { Width = CanvasWidth, Height = CanvasHeight, Background = Brushes.Transparent };
        if (!document.RootElement.TryGetProperty("sources", out var sources) || sources.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("La escena OBS no tiene 'sources'.");
        foreach (var source in sources.EnumerateArray())
        {
            var id = Text(source, "id") ?? "";
            var visible = !source.TryGetProperty("visible", out var flag) || flag.ValueKind != JsonValueKind.False;
            if (!visible || !source.TryGetProperty("settings", out var settings))
                continue;
            UIElement? visual = id switch
            {
                "text_gdiplus" or "text_ft2_source" or "text_gdiplus_v2" or "text_ft2_source_v2" => BuildText(settings, title, line),
                "image_source" => BuildImage(settings),
                "color_source" or "color_source_v2" or "color_source_v3" => BuildColor(settings),
                _ => null
            };
            if (visual is null)
                continue;
            var (x, y) = Position(source);
            var scale = ScaleOf(source);
            Canvas.SetLeft(visual, x);
            Canvas.SetTop(visual, y);
            if (visual is FrameworkElement element && Math.Abs(scale - 1) > 0.01)
                element.LayoutTransform = new ScaleTransform(scale, scale);
            canvas.Children.Add(visual);
        }
        return canvas;
    }

    static FrameworkElement BuildText(JsonElement settings, string title, string line)
    {
        var text = settings.TryGetProperty("text", out var textValue) ? textValue.GetString() ?? "" : "";
        text = text.Replace("{{title}}", title, StringComparison.OrdinalIgnoreCase)
                   .Replace("{{line}}", line, StringComparison.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text) || text.Equals("TITLE", StringComparison.OrdinalIgnoreCase))
            text = title;
        var block = new TextBlock
        {
            Text = text,
            FontFamily = new FontFamily(Face(settings, "Arial")),
            FontSize = FontSize(settings, 64),
            FontWeight = FontWeight(settings),
            Foreground = new SolidColorBrush(ColorOf(settings, 0xFFFFFFFF)),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = CanvasWidth - 80
        };
        return block;
    }

    static FrameworkElement? BuildImage(JsonElement settings)
    {
        var file = settings.TryGetProperty("file", out var value) ? value.GetString() : null;
        if (string.IsNullOrWhiteSpace(file) || !File.Exists(file))
            return null;
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.UriSource = new Uri(file);
        bitmap.EndInit();
        bitmap.Freeze();
        return new Image { Source = bitmap, Width = bitmap.PixelWidth, Height = bitmap.PixelHeight, Stretch = Stretch.Uniform };
    }

    static FrameworkElement? BuildColor(JsonElement settings)
    {
        var width = settings.TryGetProperty("width", out var w) && w.TryGetInt32(out var widthValue) ? widthValue : CanvasWidth;
        var height = settings.TryGetProperty("height", out var h) && h.TryGetInt32(out var heightValue) ? heightValue : CanvasHeight;
        return new Rectangle { Width = width, Height = height, Fill = new SolidColorBrush(ColorOf(settings, 0x80000000)) };
    }

    static double PositionValue(JsonElement source, string name)
    {
        if (!source.TryGetProperty("pos", out var position) || !position.TryGetProperty(name, out var value))
            return 0;
        return value.TryGetDouble(out var result) ? result : 0;
    }

    static (double X, double Y) Position(JsonElement source) => (PositionValue(source, "x"), PositionValue(source, "y"));

    static double ScaleOf(JsonElement source)
    {
        if (!source.TryGetProperty("scale", out var scale) || !scale.TryGetProperty("x", out var sx))
            return 1.0;
        return sx.TryGetDouble(out var value) && value > 0.01 ? value : 1.0;
    }

    static string? Text(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    static string Face(JsonElement settings, string fallback) =>
        settings.TryGetProperty("font", out var font) && font.TryGetProperty("face", out var face) && face.ValueKind == JsonValueKind.String
            ? face.GetString() ?? fallback
            : fallback;

    static double FontSize(JsonElement settings, double fallback) =>
        settings.TryGetProperty("font", out var font) && font.TryGetProperty("size", out var size) && size.TryGetDouble(out var value)
            ? value
            : fallback;

    static FontWeight FontWeight(JsonElement settings)
    {
        if (!settings.TryGetProperty("font", out var font) || !font.TryGetProperty("style", out var style))
            return FontWeights.Normal;
        var text = style.ValueKind == JsonValueKind.String ? style.GetString() ?? "" : "";
        return text.Contains("Bold", StringComparison.OrdinalIgnoreCase) ? FontWeights.Bold : FontWeights.Normal;
    }

    static Color ColorOf(JsonElement settings, uint fallback)
    {
        if (!settings.TryGetProperty("color", out var color))
            return ColorFrom(fallback);
        if (color.ValueKind == JsonValueKind.Number && color.TryGetUInt32(out var numeric))
            return ColorFrom(numeric);
        if (color.ValueKind == JsonValueKind.String && uint.TryParse(color.GetString(), out var parsed))
            return ColorFrom(parsed);
        return ColorFrom(fallback);
    }

    // OBS guarda el color como 0xAABBGGRR
    static Color ColorFrom(uint argb) => Color.FromArgb(
        (byte)((argb >> 24) & 0xFF),
        (byte)(argb & 0xFF),
        (byte)((argb >> 8) & 0xFF),
        (byte)((argb >> 16) & 0xFF));
}
