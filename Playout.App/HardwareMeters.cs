using System.Diagnostics;

namespace Playout;

public sealed class HardwareMeters : IDisposable
{
    readonly PerformanceCounter? _cpu;
    List<PerformanceCounter> _gpu = [];
    DateTime _gpuRefreshed = DateTime.MinValue;

    public HardwareMeters()
    {
        try
        {
            _cpu = new PerformanceCounter("Processor Information", "% Processor Time", "_Total", true);
            _cpu.NextValue();
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _cpu = null;
        }
    }

    public double Cpu()
    {
        try
        {
            return _cpu is null ? -1 : Math.Clamp(_cpu.NextValue(), 0, 100);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return -1;
        }
    }

    public double Gpu()
    {
        if (DateTime.UtcNow - _gpuRefreshed > TimeSpan.FromSeconds(5))
            RefreshGpu();
        if (_gpu.Count == 0)
            return -1;
        double total = 0;
        foreach (var counter in _gpu)
        {
            try
            {
                total += Math.Clamp(counter.NextValue(), 0, 100);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
            }
        }
        return Math.Clamp(total, 0, 100);
    }

    void RefreshGpu()
    {
        _gpuRefreshed = DateTime.UtcNow;
        try
        {
            var category = new PerformanceCounterCategory("GPU Engine");
            var names = category.GetInstanceNames()
                .Where(name => name.Contains("engtype_3D", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            foreach (var counter in _gpu)
                counter.Dispose();
            _gpu = names
                .Select(name => TryCreate(name))
                .Where(counter => counter is not null)
                .Select(counter => counter!)
                .ToList();
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _gpu = [];
        }
    }

    static PerformanceCounter? TryCreate(string instance)
    {
        try
        {
            return new PerformanceCounter("GPU Engine", "Utilization Percentage", instance, true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    public void Dispose()
    {
        _cpu?.Dispose();
        foreach (var counter in _gpu)
            counter.Dispose();
        _gpu = [];
    }
}
