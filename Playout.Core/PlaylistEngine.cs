namespace Playout.Core;

public enum ClockAction
{
    None,
    Hold,
    Advance
}

public sealed record Cue(int Index, string Path, double InSeconds, double OutSeconds);

public sealed class PlaylistEngine
{
    public PlaylistDocument Document { get; private set; }
    public int? OnAirIndex { get; private set; }
    public int? PreviewIndex { get; private set; }
    public bool Automation { get; set; } = true;
    public bool Loop { get; set; }

    public PlaylistEngine(PlaylistDocument? document = null)
    {
        Document = document ?? new PlaylistDocument();
    }

    public void Replace(PlaylistDocument document)
    {
        Document = document ?? throw new ArgumentNullException(nameof(document));
        OnAirIndex = null;
        PreviewIndex = null;
    }

    public int Add(PlaylistItem item) => Insert(Document.Items.Count, item);

    public int Insert(int index, PlaylistItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (index < 0 || index > Document.Items.Count)
            index = Document.Items.Count;
        Document.Items.Insert(index, item);
        if (OnAirIndex >= index)
            OnAirIndex++;
        if (PreviewIndex >= index)
            PreviewIndex++;
        return index;
    }

    public void RemoveAt(int index)
    {
        if (!InRange(index))
            return;
        if (OnAirIndex == index)
            OnAirIndex = null;
        else if (OnAirIndex > index)
            OnAirIndex--;
        if (PreviewIndex == index)
            PreviewIndex = null;
        else if (PreviewIndex > index)
            PreviewIndex--;
        Document.Items.RemoveAt(index);
    }

    public void Move(int from, int to)
    {
        if (!InRange(from) || to < 0 || to >= Document.Items.Count || from == to)
            return;
        var item = Document.Items[from];
        Document.Items.RemoveAt(from);
        Document.Items.Insert(to, item);
        OnAirIndex = Remap(OnAirIndex, from, to);
        PreviewIndex = Remap(PreviewIndex, from, to);
    }

    public Cue? Prepare(int index)
    {
        if (!InRange(index))
            return null;
        var item = Document.Items[index];
        if (string.IsNullOrWhiteSpace(item.MediaPath))
        {
            item.Status = ItemStatus.Absent;
            return null;
        }

        ClearStatus(ItemStatus.Preparing);
        item.Status = ItemStatus.Preparing;
        PreviewIndex = index;
        return CueOf(index);
    }

    public void Arm(int index)
    {
        if (!InRange(index))
            return;
        ClearStatus(ItemStatus.Preparing);
        if (Document.Items[index].Status != ItemStatus.OnAir)
            Document.Items[index].Status = ItemStatus.Preparing;
        PreviewIndex = index;
    }

    public void ResetFinished()
    {
        foreach (var item in Document.Items)
        {
            if (item.Status is ItemStatus.Aired or ItemStatus.Interrupted or ItemStatus.Skipped or ItemStatus.Preparing)
                item.Status = ItemStatus.Ready;
        }
        if (OnAirIndex is null)
            PreviewIndex = null;
    }

    public Cue? Take(bool finished = false)
    {
        var target = PlayablePreview() ?? NextPlayable(OnAirIndex ?? -1);
        if (target is null && Loop && finished && OnAirIndex is int again)
            target = again;
        if (target is null)
            return null;

        if (OnAirIndex is int air && air != target.Value && InRange(air) && Document.Items[air].Status == ItemStatus.OnAir)
            Document.Items[air].Status = finished ? ItemStatus.Aired : ItemStatus.Interrupted;

        var item = Document.Items[target.Value];
        item.Status = ItemStatus.OnAir;
        OnAirIndex = target;
        ClearStatus(ItemStatus.Preparing);
        PreviewIndex = NextPlayable(target.Value);
        if (PreviewIndex is int preview)
            Document.Items[preview].Status = ItemStatus.Preparing;
        return CueOf(target.Value);
    }

    public void MarkAbsent(int index)
    {
        if (!InRange(index))
            return;
        Document.Items[index].Status = ItemStatus.Absent;
        if (OnAirIndex == index)
            OnAirIndex = null;
        if (PreviewIndex == index)
            PreviewIndex = NextPlayable(index);
    }

    public void CompleteOnAir()
    {
        if (OnAirIndex is int index && InRange(index))
            Document.Items[index].Status = ItemStatus.Aired;
        OnAirIndex = null;
    }

    public void Skip(int index)
    {
        if (!InRange(index))
            return;
        Document.Items[index].Status = ItemStatus.Skipped;
        if (OnAirIndex == index)
            OnAirIndex = null;
        if (PreviewIndex == index)
        {
            PreviewIndex = NextPlayable(index);
            if (PreviewIndex is int preview)
                Document.Items[preview].Status = ItemStatus.Preparing;
        }
    }

    public void Stop(bool finished = false)
    {
        if (OnAirIndex is int index && InRange(index) && Document.Items[index].Status == ItemStatus.OnAir)
            Document.Items[index].Status = finished ? ItemStatus.Aired : ItemStatus.Interrupted;
        OnAirIndex = null;
    }

    public ClockAction OnProgramClock(double positionSeconds, double knownDuration = 0)
    {
        if (OnAirIndex is not int index || !InRange(index))
            return ClockAction.None;
        var item = Document.Items[index];
        if (item.Status != ItemStatus.OnAir)
            return ClockAction.None;
        var end = item.OutSeconds > item.InSeconds ? item.OutSeconds : knownDuration;
        if (end <= item.InSeconds)
            return ClockAction.None;
        if (positionSeconds + 0.08 < end)
            return ClockAction.None;
        return Automation ? ClockAction.Advance : ClockAction.Hold;
    }

    public Cue? PreviewCue() => PreviewIndex is int index ? CueOf(index) : null;

    private Cue? CueOf(int index)
    {
        var item = Document.Items[index];
        if (string.IsNullOrWhiteSpace(item.MediaPath))
            return null;
        return new Cue(index, item.MediaPath, item.InSeconds, item.OutSeconds);
    }

    private int? PlayablePreview()
    {
        if (PreviewIndex is not int index || !CanPlay(index))
            return null;
        return index;
    }

    private int? NextPlayable(int after)
    {
        var found = Scan(after + 1, Document.Items.Count);
        if (found is not null || !Loop)
            return found;
        for (var i = 0; i < Document.Items.Count; i++)
        {
            if (Document.Items[i].Status == ItemStatus.Aired)
                Document.Items[i].Status = ItemStatus.Ready;
        }
        return Scan(0, Document.Items.Count);
    }

    private int? Scan(int start, int end)
    {
        for (var i = start; i < end; i++)
        {
            if (CanPlay(i))
                return i;
        }
        return null;
    }

    private bool CanPlay(int index)
    {
        if (!InRange(index) || !Document.Items[index].Checked)
            return false;
        var status = Document.Items[index].Status;
        return status is ItemStatus.Ready or ItemStatus.Preparing or ItemStatus.Interrupted;
    }

    private void ClearStatus(ItemStatus status)
    {
        foreach (var item in Document.Items)
        {
            if (item.Status == status)
                item.Status = ItemStatus.Ready;
        }
    }

    private bool InRange(int index) => index >= 0 && index < Document.Items.Count;

    private static int? Remap(int? index, int from, int to)
    {
        if (index is not int i)
            return null;
        if (i == from)
            return to;
        if (from < to && i > from && i <= to)
            return i - 1;
        if (to < from && i >= to && i < from)
            return i + 1;
        return i;
    }
}
