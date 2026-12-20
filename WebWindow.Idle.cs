using Microsoft.Web.WebView2.Core;

namespace MapleBar;

// 안 쓰는 웹 창 정리: 최소화했거나 숨긴 창은 잠깐 뒤 잠재우고, 숨겨 둔 채 오래된 경매장 창은 닫는다.
// 화면에 보이는 창, 뮤직·방송·영상 재생 창, 소리가 나는 창은 건드리지 않는다.
public partial class WebWindow
{
    static readonly TimeSpan SleepAfter = TimeSpan.FromMinutes(3);
    static readonly TimeSpan CloseAfter = TimeSpan.FromMinutes(30);
    // [전역] 열린 창이 있을 때만 돈다 (UI 스레드에서만 쓴다)
    static readonly System.Windows.Forms.Timer idleTimer = MakeIdleTimer();

    DateTime? hiddenAt; // 안 보이기 시작한 때 (보이면 null)
    bool asleep;

    static System.Windows.Forms.Timer MakeIdleTimer()
    {
        var t = new System.Windows.Forms.Timer { Interval = 15_000 };
        t.Tick += (_, _) => TidyIdle();
        return t;
    }

    // 경매장 안에 붙은 배율표는 경매장 창을 따라간다
    bool OutOfSight
    {
        get
        {
            var root = wearHost is { IsDisposed: false } h ? h : this;
            return !root.Visible || root.WindowState == FormWindowState.Minimized;
        }
    }

    // 잠들면 노래·방송이 끊기는 창
    bool KeepAwake => kind is SiteKind.Music or SiteKind.YouTubePlayer or SiteKind.YouTubeComments
        or SiteKind.Live or SiteKind.LivePlayer or SiteKind.LiveChat;

    /// <summary>창을 만들 때 한 번 부른다: 다시 보이는 순간 바로 깨운다</summary>
    void WatchIdle()
    {
        void Seen()
        {
            if (OutOfSight) return;
            Wake();
            wearChild?.Wake();
        }
        VisibleChanged += (_, _) => Seen();
        Resize += (_, _) => Seen();
        Activated += (_, _) => Seen();
        idleTimer.Start();
    }

    static void TidyIdle()
    {
        if (open.Count == 0) { idleTimer.Stop(); return; }
        var now = DateTime.UtcNow;
        foreach (var w in open.ToList()) // 닫으면 목록이 바뀐다
        {
            if (w.IsDisposed || w.KeepAwake) continue;
            if (!w.OutOfSight) { w.hiddenAt = null; w.Wake(); continue; }
            var since = w.hiddenAt ?? now;
            w.hiddenAt = since;
            var gone = now - since;
            // ✕로 숨겨 둔 경매장 창 (숨은 창은 이것뿐이다)
            if (gone >= CloseAfter && w.TopLevel && !w.Visible)
            {
                w.reallyClose = true;
                w.Close();
            }
            else if (gone >= SleepAfter && !w.asleep) _ = w.SleepAsync();
        }
    }

    async Task SleepAsync()
    {
        var cw = web.CoreWebView2;
        if (cw == null) return;
        try
        {
            if (cw.IsDocumentPlayingAudio) return;
            asleep = true;
            web.Visible = false; // 보이는 웹 화면은 잠재울 수 없다
            cw.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
            await cw.TrySuspendAsync();
            // 기다리는 사이 깨웠으면 잠든 채로 남지 않게 한다
            if (!asleep && !IsDisposed && cw.IsSuspended) cw.Resume();
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            Log.Write("web", "안 쓰는 창을 잠재우지 못함", ex);
            Wake();
        }
    }

    /// <summary>잠든 창을 깨운다. 안 보이는 창에 스크립트를 돌리기 전에도 부른다</summary>
    void Wake()
    {
        if (!asleep || IsDisposed) return;
        asleep = false;
        hiddenAt = null;
        try
        {
            web.Visible = true;
            var cw = web.CoreWebView2;
            if (cw == null) return;
            cw.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
            if (cw.IsSuspended) cw.Resume();
        }
        catch (Exception ex) { Log.Write("web", "잠든 창을 깨우지 못함", ex); }
    }
}
