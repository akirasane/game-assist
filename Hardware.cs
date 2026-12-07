using LibreHardwareMonitor.Hardware;

namespace GameAssist;

/// <summary>Percent, °C, watts and GB. Null means the sensor is not available.</summary>
record HardwareReading(
    float? CpuLoad = null, float? CpuTemp = null,
    float? GpuLoad = null, float? GpuTemp = null, float? GpuPower = null,
    float? VramUsed = null, float? VramTotal = null,
    float? RamUsed = null, float? RamTotal = null,
    string? Error = null);

/// <summary>Polls CPU, GPU and RAM sensors once a second off the UI thread.</summary>
sealed class HardwareMonitor : IDisposable
{
    readonly Computer _computer = new() { IsCpuEnabled = true, IsGpuEnabled = true, IsMemoryEnabled = true };
    readonly CancellationTokenSource _stop = new();
    Task? _loop;

    public volatile HardwareReading Latest = new();

    public void Start() => _loop = Task.Run(async () =>
    {
        try
        {
            _computer.Open();
            while (!_stop.IsCancellationRequested)
            {
                foreach (var h in _computer.Hardware) h.Update();
                Latest = Collect();
                await Task.Delay(1000, _stop.Token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Latest = new(Error: "Sensors failed: " + e.Message); }
    });

    HardwareReading Collect()
    {
        var all = _computer.Hardware;

        var cpu = all.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
        // With an integrated and a discrete GPU, show the one with the most memory.
        var gpu = all.Where(h => h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
            .MaxBy(h => Value(h, SensorType.SmallData, "GPU Memory Total") ?? 0);
        var ram = all.FirstOrDefault(h => h.HardwareType == HardwareType.Memory && Value(h, SensorType.Data, "Memory Used") != null
            && !h.Name.Contains("Virtual"));

        var ramUsed = Value(ram, SensorType.Data, "Memory Used");

        return new HardwareReading(
            Value(cpu, SensorType.Load, "CPU Total"),
            // Needs the PawnIO driver; hidden when unavailable.
            Value(cpu, SensorType.Temperature, "CPU Package") ?? Value(cpu, SensorType.Temperature, "Core (Tctl/Tdie)"),
            Value(gpu, SensorType.Load, "GPU Core"),
            Value(gpu, SensorType.Temperature, "GPU Core"),
            Value(gpu, SensorType.Power, "GPU Package"),
            Value(gpu, SensorType.SmallData, "GPU Memory Used") / 1024,
            Value(gpu, SensorType.SmallData, "GPU Memory Total") / 1024,
            ramUsed,
            ramUsed + Value(ram, SensorType.Data, "Memory Available"));
    }

    static float? Value(IHardware? h, SensorType type, string name) =>
        h?.Sensors.FirstOrDefault(s => s.SensorType == type && s.Name == name)?.Value is float v && v > 0 ? v
        : type == SensorType.Load && h?.Sensors.Any(s => s.SensorType == type && s.Name == name) == true ? 0 : null;

    public void Dispose()
    {
        _stop.Cancel();
        _loop?.Wait(3000);
        _computer.Close();
    }
}
