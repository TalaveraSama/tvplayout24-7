using System.Buffers.Binary;

namespace Playout.Core;

public sealed class AudioLeveler
{
    const double TargetDb = -18;
    const short Ceiling = 28000;
    double _gain = 1;

    public double Gain => _gain;

    public void Reset() => _gain = 1;

    public void Process(byte[] pcm)
    {
        if (pcm.Length < 4)
            return;
        var count = pcm.Length / 2;
        double sum = 0;
        for (var i = 0; i + 1 < pcm.Length; i += 2)
        {
            var sample = BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i, 2));
            sum += sample * (double)sample;
        }
        var rms = Math.Sqrt(sum / count);
        if (rms >= 180)
        {
            var target = 32768d * Math.Pow(10, TargetDb / 20d);
            var desired = Math.Clamp(target / rms, 0.4, 2.5);
            var rate = desired < _gain ? 0.45 : 0.12;
            _gain += (desired - _gain) * rate;
        }
        for (var i = 0; i + 1 < pcm.Length; i += 2)
        {
            var sample = BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i, 2));
            var shaped = sample * _gain;
            if (shaped > Ceiling)
                shaped = Ceiling;
            else if (shaped < -Ceiling)
                shaped = -Ceiling;
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i, 2), (short)Math.Round(shaped));
        }
    }
}
