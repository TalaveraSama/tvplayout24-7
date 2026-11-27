using System.Runtime.InteropServices;

namespace Playout;

sealed class SpeakerOutput : IDisposable
{
    const int Rate = 48000;
    const int FrameBytes = Rate / 50 * 4;
    const int Slots = 16;
    const int Capacity = Rate * 4 * 2;
    const uint Done = 1;
    const uint Prepared = 2;
    const uint InQueue = 4;

    static readonly int FlagOffset = (int)Marshal.OffsetOf<WaveHeader>(nameof(WaveHeader.Flags));
    static readonly int LengthOffset = (int)Marshal.OffsetOf<WaveHeader>(nameof(WaveHeader.BufferLength));

    readonly Slot[] _slots = new Slot[Slots];
    readonly byte[] _ring = new byte[Capacity];
    readonly object _gate = new();
    readonly ManualResetEventSlim _wake = new(false);
    readonly Thread _pump;
    IntPtr _wave;
    int _head;
    int _size;
    bool _open;
    bool _paused;
    bool _disposed;

    public SpeakerOutput()
    {
        var format = new WaveFormat
        {
            FormatTag = 1,
            Channels = 2,
            SamplesPerSecond = Rate,
            BitsPerSample = 16,
            BlockAlign = 4,
            AverageBytesPerSecond = Rate * 4,
            ExtraSize = 0
        };
        if (waveOutOpen(out _wave, 0xFFFFFFFF, ref format, IntPtr.Zero, IntPtr.Zero, 0) != 0)
        {
            _pump = new Thread(() => { }) { IsBackground = true };
            return;
        }
        var headerSize = Marshal.SizeOf<WaveHeader>();
        for (var i = 0; i < Slots; i++)
        {
            var bytes = new byte[FrameBytes];
            var data = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            var header = Marshal.AllocHGlobal(headerSize);
            var native = new WaveHeader
            {
                Data = data.AddrOfPinnedObject(),
                BufferLength = FrameBytes
            };
            Marshal.StructureToPtr(native, header, false);
            _slots[i] = new Slot(bytes, data, header);
        }
        _open = true;
        _pump = new Thread(Pump) { IsBackground = true, Name = "playout-speaker" };
        _pump.Start();
    }

    public void Write(ReadOnlySpan<byte> pcm)
    {
        if (!_open || pcm.Length < 4)
            return;
        var length = pcm.Length - (pcm.Length % 4);
        lock (_gate)
        {
            if (_disposed)
                return;
            if (_size + length > Capacity)
            {
                var drop = _size + length - Capacity;
                drop -= drop % 4;
                _head = (_head + drop) % Capacity;
                _size -= drop;
            }
            var offset = (_head + _size) % Capacity;
            var first = Math.Min(length, Capacity - offset);
            pcm[..first].CopyTo(_ring.AsSpan(offset, first));
            if (first < length)
                pcm[first..length].CopyTo(_ring.AsSpan(0, length - first));
            _size += length;
        }
        _wake.Set();
    }

    public void Pause()
    {
        lock (_gate)
        {
            _paused = true;
            if (_open)
                waveOutPause(_wave);
        }
    }

    public void Resume()
    {
        lock (_gate)
        {
            _paused = false;
            if (_open)
                waveOutRestart(_wave);
        }
        _wake.Set();
    }

    public void Flush()
    {
        lock (_gate)
        {
            _head = 0;
            _size = 0;
            if (_open)
                waveOutReset(_wave);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _paused = true;
        }
        _wake.Set();
        if (_pump.IsAlive)
            _pump.Join(400);
        lock (_gate)
        {
            if (_open)
            {
                waveOutReset(_wave);
                foreach (var slot in _slots)
                {
                    if (slot is null)
                        continue;
                    waveOutUnprepareHeader(_wave, slot.Header, (uint)Marshal.SizeOf<WaveHeader>());
                    slot.Data.Free();
                    Marshal.FreeHGlobal(slot.Header);
                }
                waveOutClose(_wave);
            }
            _open = false;
        }
        _wake.Dispose();
    }

    void Pump()
    {
        while (true)
        {
            _wake.Wait(20);
            var deviceFull = false;
            lock (_gate)
            {
                if (_disposed)
                    return;
                if (!_open || _paused)
                    continue;
                while (_size >= FrameBytes)
                {
                    var slot = FreeSlot();
                    if (slot is null)
                    {
                        deviceFull = true;
                        break;
                    }
                    var first = Math.Min(FrameBytes, Capacity - _head);
                    _ring.AsSpan(_head, first).CopyTo(slot.Bytes);
                    if (first < FrameBytes)
                        _ring.AsSpan(0, FrameBytes - first).CopyTo(slot.Bytes.AsSpan(first));
                    _head = (_head + FrameBytes) % Capacity;
                    _size -= FrameBytes;
                    Marshal.WriteInt32(slot.Header, LengthOffset, FrameBytes);
                    var flags = (uint)Marshal.ReadInt32(slot.Header, FlagOffset);
                    if ((flags & Prepared) == 0 && waveOutPrepareHeader(_wave, slot.Header, (uint)Marshal.SizeOf<WaveHeader>()) != 0)
                        break;
                    waveOutWrite(_wave, slot.Header, (uint)Marshal.SizeOf<WaveHeader>());
                }
                if (_size < FrameBytes)
                    _wake.Reset();
            }
            if (deviceFull)
                Thread.Sleep(5);
        }
    }

    Slot? FreeSlot()
    {
        foreach (var slot in _slots)
        {
            var flags = (uint)Marshal.ReadInt32(slot.Header, FlagOffset);
            if ((flags & InQueue) != 0)
                continue;
            if ((flags & Prepared) != 0 && (flags & Done) == 0)
                continue;
            return slot;
        }
        return null;
    }

    sealed record Slot(byte[] Bytes, GCHandle Data, IntPtr Header);

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct WaveFormat
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSecond;
        public uint AverageBytesPerSecond;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort ExtraSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WaveHeader
    {
        public IntPtr Data;
        public uint BufferLength;
        public uint BytesRecorded;
        public IntPtr User;
        public uint Flags;
        public uint Loops;
        public IntPtr Next;
        public IntPtr Reserved;
    }

    [DllImport("winmm.dll")]
    static extern uint waveOutOpen(out IntPtr hwo, uint deviceId, ref WaveFormat format, IntPtr callback, IntPtr instance, uint flags);

    [DllImport("winmm.dll")]
    static extern uint waveOutPrepareHeader(IntPtr hwo, IntPtr header, uint size);

    [DllImport("winmm.dll")]
    static extern uint waveOutUnprepareHeader(IntPtr hwo, IntPtr header, uint size);

    [DllImport("winmm.dll")]
    static extern uint waveOutWrite(IntPtr hwo, IntPtr header, uint size);

    [DllImport("winmm.dll")]
    static extern uint waveOutPause(IntPtr hwo);

    [DllImport("winmm.dll")]
    static extern uint waveOutRestart(IntPtr hwo);

    [DllImport("winmm.dll")]
    static extern uint waveOutReset(IntPtr hwo);

    [DllImport("winmm.dll")]
    static extern uint waveOutClose(IntPtr hwo);
}
