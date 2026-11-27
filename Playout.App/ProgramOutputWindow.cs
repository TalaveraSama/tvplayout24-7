using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Playout;

public sealed class ProgramOutputWindow : Window
{
    public ProgramOutputWindow(Visual source)
    {
        Title = "Programa";
        Background = Brushes.Black;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Content = new Rectangle
        {
            Fill = new VisualBrush(source)
            {
                Stretch = Stretch.Uniform
            }
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
                Close();
        };
    }

    public void PlaceOn(Rect pixelBounds)
    {
        WindowState = WindowState.Normal;
        Left = pixelBounds.Left;
        Top = pixelBounds.Top;
        Width = 320;
        Height = 180;
        Show();
        WindowState = WindowState.Maximized;
        Activate();
    }
}

internal static class Monitors
{
    public static IReadOnlyList<Rect> All()
    {
        var list = new List<Rect>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr _, IntPtr _, ref RECT rect, IntPtr _) =>
        {
            list.Add(new Rect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    private delegate bool MonitorProc(IntPtr monitor, IntPtr hdc, ref RECT rect, IntPtr data);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorProc proc, IntPtr data);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
