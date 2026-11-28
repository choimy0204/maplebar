using System.Diagnostics;
using System.Runtime.InteropServices;

using static MapleBar.Native;

namespace MapleBar;

/// <summary>메이플이 켜져 있는지, 지금 메이플 창을 쓰고 있는지만 본다.
/// 게임 프로세스를 열거나 건드리지 않고, 게임 창의 위치와 크기도 읽지 않는다.</summary>
static class Game
{
    /// <summary>지금 켜져 있는 메이플 프로세스 번호들.</summary>
    static HashSet<uint> MaplePids()
    {
        var set = new HashSet<uint>();
        foreach (var p in Process.GetProcessesByName("MapleStory")) { set.Add((uint)p.Id); p.Dispose(); }
        return set;
    }

    static HashSet<uint> fgPids = new();
    static DateTime fgPidsAt;

    /// <summary>지금 메이플 창을 쓰고 있는지 (다른 창에서 친 글자는 세지 않으려고).</summary>
    public static bool Foreground()
    {
        if ((DateTime.Now - fgPidsAt).TotalSeconds > 2)
        {
            fgPidsAt = DateTime.Now;
            fgPids = MaplePids();
        }
        if (fgPids.Count == 0) return false;
        GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
        return fgPids.Contains(pid);
    }

    /// <summary>이 프로세스가 메이플인지. 모르는 번호면(게임을 막 다시 켰을 수 있다) 목록을 바로 새로 읽는다.</summary>
    public static bool IsGame(uint pid)
    {
        if (pid == 0) return false;
        if (fgPids.Contains(pid)) return true;
        if ((DateTime.Now - fgPidsAt).TotalSeconds < 0.5) return false;
        fgPidsAt = DateTime.Now;
        var set = MaplePids();
        fgPids = set;
        return set.Contains(pid);
    }

    static bool running;
    static DateTime runningAt;

    /// <summary>메이플스토리 프로세스가 있는지 (최소화돼 있어도 켜진 것으로 본다). 1초마다 다시 본다.</summary>
    public static bool Running()
    {
        if ((DateTime.Now - runningAt).TotalSeconds >= 1)
        {
            runningAt = DateTime.Now;
            var ps = Process.GetProcessesByName("MapleStory");
            running = ps.Length > 0;
            foreach (var p in ps) p.Dispose();
        }
        return running;
    }
}
