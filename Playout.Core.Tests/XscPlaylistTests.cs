using Playout.Core;
using Xunit;

namespace Playout.Core.Tests;

public class XscPlaylistTests
{
    private const string Sample = """
[GENERAL]
ClipNumber=2
[CLIP1]
Title=axel
Source=FILE
MediaName=C:\media\axel.mp4
Duration=1000
MarkIn=0
MarkOut=994.326666666667
Gender=Accion
Type=Pelicula
StartTime=01-01-1900 00:00:00.00
[CLIP2]
Title=Senal
Source=LINE
URL=https://example.com/live.m3u8
Duration=3000
MarkIn=0
MarkOut=0
""";

    [Fact]
    public void Reads_file_and_live_clips()
    {
        var clips = XscPlaylist.Parse(Sample);
        Assert.Equal(2, clips.Count);
        Assert.Equal("axel", clips[0].Title);
        Assert.False(clips[0].IsLive);
        Assert.Equal(994.326666666667, clips[0].MarkOut, 6);
        Assert.True(clips[1].IsLive);
        Assert.Equal("https://example.com/live.m3u8", clips[1].Path);
    }

    [Fact]
    public void Duration_in_centiseconds_is_used_when_marks_are_empty()
    {
        var clips = XscPlaylist.Parse(Sample);
        Assert.Equal(30, clips[1].Duration, 3);
    }

    [Fact]
    public void Round_trip_keeps_title_marks_and_gender()
    {
        var clips = XscPlaylist.Parse(Sample);
        var text = XscPlaylist.Serialize(clips);
        var again = XscPlaylist.Parse(text);
        Assert.Equal(clips.Count, again.Count);
        Assert.Equal(clips[0].Title, again[0].Title);
        Assert.Equal(clips[0].Gender, again[0].Gender);
        Assert.Equal(clips[0].MarkOut, again[0].MarkOut, 3);
        Assert.True(again[1].IsLive);
    }

    [Fact]
    public void Real_xtv_sample_parses()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "..", "Program Files (x86)", "XTV Suite", "XtvLogs", "XtvActivePlaylist.xsc");
        if (!File.Exists(path))
            return;
        var clips = XscPlaylist.Read(path);
        Assert.NotEmpty(clips);
        Assert.Equal("axel", clips[0].Title);
    }
}
