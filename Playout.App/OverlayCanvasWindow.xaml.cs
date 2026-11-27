using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Playout;

public partial class OverlayCanvasWindow : Window
{
    readonly AppSession _session;
    FrameworkElement? _drag;
    bool _resize;
    bool _fromSlider;
    Point _grab;
    double _left;
    double _top;
    double _width;
    double _height;

    public OverlayCanvasWindow(AppSession session, ImageSource? logo, string title, string line, Color back, Color ink, Color accent)
    {
        InitializeComponent();
        _session = session;
        if (logo is not null)
        {
            LogoArt.Source = logo;
            LogoLabel.Visibility = Visibility.Collapsed;
        }
        back.A = 210;
        BarBox.Background = new SolidColorBrush(back);
        BarAccent.Background = new SolidColorBrush(accent);
        BarKicker.Foreground = new SolidColorBrush(accent);
        BarTitle.Foreground = new SolidColorBrush(ink);
        BarLine.Foreground = new SolidColorBrush(ink);
        if (!string.IsNullOrWhiteSpace(title))
            BarTitle.Text = title;
        if (!string.IsNullOrWhiteSpace(line))
            BarLine.Text = line;
        Place(LogoBox, session.LogoX, session.LogoY, session.LogoW, session.LogoH);
        Place(BarBox, session.BarX, session.BarY, session.BarW, session.BarH);
        FitBarText();
        SyncSliders();
        GuidesBox.IsChecked = true;
    }

    void SyncSliders()
    {
        _fromSlider = true;
        BarWidth.Value = BarBox.Width / Stage.Width * 100;
        BarHeight.Value = BarBox.Height / Stage.Height * 100;
        LogoWidth.Value = LogoBox.Width / Stage.Width * 100;
        LogoHeight.Value = LogoBox.Height / Stage.Height * 100;
        _fromSlider = false;
    }

    void Size_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_fromSlider || Stage is null || BarBox is null || LogoBox is null
            || BarWidth is null || BarHeight is null || LogoWidth is null || LogoHeight is null)
            return;
        if (ReferenceEquals(sender, BarWidth) || ReferenceEquals(sender, BarHeight))
        {
            BarBox.Width = Stage.Width * BarWidth.Value / 100;
            BarBox.Height = Stage.Height * BarHeight.Value / 100;
            KeepInside(BarBox);
            FitBarText();
        }
        if (ReferenceEquals(sender, LogoWidth) || ReferenceEquals(sender, LogoHeight))
        {
            LogoBox.Width = Stage.Width * LogoWidth.Value / 100;
            LogoBox.Height = Stage.Height * LogoHeight.Value / 100;
            KeepInside(LogoBox);
        }
    }

    void Guides_Changed(object sender, RoutedEventArgs e)
    {
        var visibility = (sender as CheckBox)?.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Action169.Visibility = visibility;
        Title169.Visibility = visibility;
        Safe43.Visibility = visibility;
        Title43.Visibility = visibility;
        Label169.Visibility = visibility;
        Label43.Visibility = visibility;
    }

    void KeepInside(FrameworkElement box)
    {
        var left = Canvas.GetLeft(box);
        var top = Canvas.GetTop(box);
        if (double.IsNaN(left))
            left = 0;
        if (double.IsNaN(top))
            top = 0;
        Canvas.SetLeft(box, Math.Clamp(left, 0, Math.Max(0, Stage.Width - box.Width)));
        Canvas.SetTop(box, Math.Clamp(top, 0, Math.Max(0, Stage.Height - box.Height)));
    }

    void Place(FrameworkElement box, double x, double y, double w, double h)
    {
        var width = Math.Clamp(w, 0.08, 0.98) * Stage.Width;
        var height = Math.Clamp(h, 0.08, 0.5) * Stage.Height;
        Canvas.SetLeft(box, Math.Clamp(x, 0, 0.9) * Stage.Width);
        Canvas.SetTop(box, Math.Clamp(y, 0, 0.9) * Stage.Height);
        box.Width = width;
        box.Height = height;
    }

    void BeginDrag(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement box)
            return;
        _drag = box;
        _grab = e.GetPosition(Stage);
        _left = Canvas.GetLeft(box);
        _top = Canvas.GetTop(box);
        _width = box.Width;
        _height = box.Height;
        var local = e.GetPosition(box);
        _resize = local.X > box.Width - 22 && local.Y > box.Height - 22;
        box.CaptureMouse();
        e.Handled = true;
    }

    void Drag(object sender, MouseEventArgs e)
    {
        if (_drag is null || e.LeftButton != MouseButtonState.Pressed)
            return;
        var point = e.GetPosition(Stage);
        var dx = point.X - _grab.X;
        var dy = point.Y - _grab.Y;
        if (_resize)
        {
            _drag.Width = Math.Clamp(_width + dx, 80, Stage.Width - _left);
            _drag.Height = Math.Clamp(_height + dy, 36, Stage.Height - _top);
        }
        else
        {
            Canvas.SetLeft(_drag, Math.Clamp(_left + dx, 0, Stage.Width - _drag.Width));
            Canvas.SetTop(_drag, Math.Clamp(_top + dy, 0, Stage.Height - _drag.Height));
        }
        if (ReferenceEquals(_drag, BarBox))
            FitBarText();
        SyncSliders();
    }

    void EndDrag(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement box)
            box.ReleaseMouseCapture();
        _drag = null;
    }

    void FitBarText()
    {
        BarKicker.FontSize = Math.Max(10, BarBox.Height * 0.16);
        BarTitle.FontSize = Math.Max(14, BarBox.Height * 0.42);
        BarLine.FontSize = Math.Max(10, BarBox.Height * 0.2);
    }

    void Reset_Click(object sender, RoutedEventArgs e)
    {
        Place(LogoBox, 0.84, 0.03, 0.13, 0.18);
        Place(BarBox, 0.02, 0.62, 0.96, 0.32);
        FitBarText();
        SyncSliders();
    }

    void Save_Click(object sender, RoutedEventArgs e)
    {
        Read(LogoBox, out var lx, out var ly, out var lw, out var lh);
        Read(BarBox, out var bx, out var by, out var bw, out var bh);
        _session.LogoX = lx;
        _session.LogoY = ly;
        _session.LogoW = lw;
        _session.LogoH = lh;
        _session.BarX = bx;
        _session.BarY = by;
        _session.BarW = bw;
        _session.BarH = bh;
        DialogResult = true;
    }

    void Read(FrameworkElement box, out double x, out double y, out double w, out double h)
    {
        x = Canvas.GetLeft(box) / Stage.Width;
        y = Canvas.GetTop(box) / Stage.Height;
        w = box.Width / Stage.Width;
        h = box.Height / Stage.Height;
    }
}
