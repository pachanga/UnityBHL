using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using bhl;

namespace UnityBHL
{

  //NOTE: split out of ControlPanel - this is Play-Mode-only runtime introspection
  //      (VMTracker-tracked VMs' pool/exec stats), a different concern from
  //      ControlPanel's Editor-time settings/compiling
  public class VMStatsWindow : EditorWindow
  {
    Vector2 _scroll;

    [MenuItem("BHL/VM Stats", priority = 20)]
    static void Open() => GetWindow<VMStatsWindow>("BHL VM Stats");

    void OnInspectorUpdate() => Repaint();

    void OnGUI()
    {
      //NOTE: re-set every frame, not just once in OnEnable - GetWindow<T>(title) replaces
      //      titleContent with a fresh title-only GUIContent right after creation, which
      //      would otherwise wipe out the image set in OnEnable
      titleContent.image = EditorCompiler.Icon;

      _scroll = EditorGUILayout.BeginScrollView(_scroll);

      if(!Application.isPlaying)
      {
        EditorGUILayout.HelpBox("VM stats are only available in Play Mode.", MessageType.Info);
      }
      else
      {
        int i = 0;
        foreach(var item in VMTracker.Tracked)
        {
          if(item.VM.TryGetTarget(out var vm))
          {
            GUILayout.Label($"=== #{++i} {item.Label} ===");
            DrawVMDebugStatus(vm);
            DrawPoolStats(vm);
          }
        }

        if(i == 0)
          EditorGUILayout.HelpBox("No tracked VMs.", MessageType.Info);

        DrawValHolderStats();
      }

      //NOTE: outside the Play Mode check, unlike the live gauges above: the define can only be
      //      switched here, and switching it is something you do before playing. The counters are
      //      static and outlive Play Mode too, so a dump after stopping still has last run's numbers
      DrawOpcodeStats();

      EditorGUILayout.EndScrollView();
    }

    string _opcodes;
    //NOTE: when Reset was last pressed, to say what the counts are *per*. Negative means never reset
    double _opcodes_since = -1;

    //NOTE: bhl counts opcodes but doesn't time itself, so the denominator here is Play Mode time
    //      since Reset - unscaled, so a paused editor doesn't dilute it, but still the game's whole
    //      frame and not the part of it spent in the VM. So the rate says how much work the game
    //      asks of BHL, not how fast the interpreter runs; it can't be read as a share of frame time.
    //      Without a Reset there is no start to measure from: the counters run from whenever the
    //      bhl assembly was loaded, which is a domain reload ago and tells you nothing
    string Measured(string dump)
    {
      var span = StatsClock.Elapsed(_opcodes_since, out double secs);
      //NOTE: no span is also a Reset from a previous Play Mode session - the clock restarted under it
      if(span == null)
        return "counted since the bhl assembly loaded - press Reset, play, then Dump to measure a stretch\n";

      var head = "counted over " + span + " since Reset";
      //NOTE: the total is bhl's own first line, parsed back rather than counted a second time
      if(TryTotal(dump, out long total))
        head += string.Format(System.Globalization.CultureInfo.InvariantCulture,
          ", {0:F1} K opcodes/sec", total / secs / 1000.0);
      return head + "\n";
    }

    const string TotalPrefix = "opcodes executed: ";

    static bool TryTotal(string dump, out long total)
    {
      total = 0;
      if(dump == null || !dump.StartsWith(TotalPrefix))
        return false;
      int end = dump.IndexOf('\n');
      if(end < 0)
        end = dump.Length;
      return long.TryParse(dump.Substring(TotalPrefix.Length, end - TotalPrefix.Length).Trim(), out total);
    }

    //NOTE: the counters are global, not per VM - they're per thread inside bhl and merged by
    //      Dump(). Counting is in the exec loop, so bhl compiles it out unless BHL_OPCODE_STATS
    //      is in Scripting Define Symbols, which is project wide and so reaches bhl's assembly too
    void DrawOpcodeStats()
    {
      EditorGUILayout.Space();
      GUILayout.Label("=== Opcodes ===");

#if BHL_OPCODE_STATS
      ScriptingDefines.Draw("BHL_OPCODE_STATS", true, null);
#else
      ScriptingDefines.Draw("BHL_OPCODE_STATS", false,
        "Counts executed opcodes and adjacent pairs. It counts in the VM's exec loop, " +
        "so leave it off when measuring speed.");
#endif

#if BHL_OPCODE_STATS
      using(new EditorGUILayout.HorizontalScope())
      {
        if(GUILayout.Button("Dump"))
        {
          var dump = VM.OpcodeStats.Dump();
          _opcodes = Measured(dump) + dump;
        }
        if(GUILayout.Button("Reset"))
        {
          VM.OpcodeStats.Reset();
          _opcodes = null;
          _opcodes_since = Time.unscaledTimeAsDouble;
        }
      }

      //NOTE: selectable rather than logged - the dump is long and what you do with it is copy it
      if(!string.IsNullOrEmpty(_opcodes))
        EditorGUILayout.SelectableLabel(_opcodes, EditorStyles.textArea,
          GUILayout.ExpandHeight(true), GUILayout.MinHeight(200));
#endif
    }

    //NOTE: BHL.VM's own status is shown in the Control Panel instead - this is for any
    //      other VMTracker-tracked VM (e.g. a pooled one) with its own debug session
    static void DrawVMDebugStatus(VM vm)
    {
      var session = BHL.GetDebugServer(vm);
      if(session == null)
        return;

      var prev = GUI.color;
      GUI.color = !session.IsConnected ? Color.yellow
                : session.IsPaused ? new Color(1f, 0.65f, 0f)
                : Color.green;
      GUILayout.Label(!session.IsConnected ? "○ Debug: waiting for client"
                    : session.IsPaused ? "● Debug: paused"
                    : "● Debug: connected");
      GUI.color = prev;
    }

    static void DrawPoolStats(VM vm)
    {
      EditorGUILayout.Space();
      GUILayout.Label("=== Pools ===");

      DrawPoolHeader();
      DrawPool("vrefs", vm.vrefs_pool.HitCount, vm.vrefs_pool.MissCount, vm.vrefs_pool.IdleCount.ToString(), vm.vrefs_pool.BusyCount);
      DrawPool("vlists", vm.vlsts_pool.HitCount, vm.vlsts_pool.MissCount, vm.vlsts_pool.IdleCount.ToString(), vm.vlsts_pool.BusyCount);
      DrawPool("vmaps", vm.vmaps_pool.HitCount, vm.vmaps_pool.MissCount, vm.vmaps_pool.IdleCount.ToString(), vm.vmaps_pool.BusyCount);
      DrawPool("fibers", vm.fibers_pool.HitCount, vm.fibers_pool.MissCount, vm.fibers_pool.IdleCount.ToString(), vm.fibers_pool.BusyCount);
      DrawPool("fptrs", vm.fptrs_pool.HitCount, vm.fptrs_pool.MissCount, vm.fptrs_pool.IdleCount.ToString(), vm.fptrs_pool.BusyCount);
      //NOTE: idle alone is unknown for coroutines: the free lists are a Pool<Coroutine> per
      //      concrete type and per thread (CoroutinePool.PoolHolder<T>), and CoroutinePool counts
      //      across them without aggregating their contents. In use is every rent which hasn't
      //      come back - a coroutine a binding made itself never went through New, and Del drops
      //      it without counting either, so the two stay in step
      DrawPool("coros", vm.coro_pool.HitCount, vm.coro_pool.MissCount, "-",
        vm.coro_pool.NewCount - vm.coro_pool.DelCount);

      GUILayout.Label("in use = handed out and not returned yet; it climbing while nothing runs is a leak.",
        EditorStyles.miniLabel);
      GUILayout.Label("reused/new count every rent since start - a low reuse % means the pool is too small.",
        EditorStyles.miniLabel);
      GUILayout.Label("a figure turns orange when it has risen on every sample for 3s - a climb, not the usual churn.",
        EditorStyles.miniLabel);

      DrawExecStats(vm);
    }

    //NOTE: where a ValueTypeEncoding.Pooled binding keeps its values. Not per VM and not per
    //      type: the pools are per held type and per thread, and bhl sums them into the one
    //      number - this is whatever ran on the editor's main thread, which is where the VM
    //      ticks. Two VMs on one thread share the pools on purpose
    static void DrawValHolderStats()
    {
      EditorGUILayout.Space();
      GUILayout.Label("=== Value holders ===");
      DrawPoolHeader();
      int held = ValHolder.Outstanding;
      bool leaking = Track("holders.busy", held, out float held_rate);
      DrawRow("holders", Cell(held + Rate(held_rate), leaking), Cell("-"), Cell("-"), Cell("-"), Cell("-"));
      GUILayout.Label("the total across every held type, on this thread; zero at rest, or something leaked.",
        EditorStyles.miniLabel);
    }

    static readonly GUILayoutOption NameWidth = GUILayout.Width(58);
    static readonly GUILayoutOption NumWidth = GUILayout.Width(86);

    static void DrawPoolHeader()
    {
      using(new EditorGUILayout.HorizontalScope())
      {
        GUILayout.Label("", EditorStyles.miniLabel, NameWidth);
        foreach(var h in new[] { "in use", "idle", "reused", "new", "reuse" })
          GUILayout.Label(h, EditorStyles.miniLabel, NumWidth);
        GUILayout.FlexibleSpace();
      }
    }

    static void DrawPool(string name, int hit, int miss, string idle, int busy)
    {
      //NOTE: what's worth looking at isn't the number, it's whether it keeps climbing - "in use"
      //      which never comes back down is a leak, and fresh allocations still arriving long
      //      after warmup means the pool is too small for what the scripts do
      bool leaking = Track(name + ".busy", busy, out float busy_rate);
      bool churning = Track(name + ".new", miss, out float new_rate);

      //NOTE: a rent is either a reuse or a fresh allocation, so the two add up to every rent
      int rents = hit + miss;
      DrawRow(name,
        Cell(busy + Rate(busy_rate), leaking),
        Cell(idle),
        Cell(hit.ToString()),
        Cell(miss + Rate(new_rate), churning),
        Cell(rents == 0 ? "-" : (100 * hit / rents) + "%"));
    }

    static string Rate(float per_sec)
    {
      return per_sec > 0 ? $" +{per_sec:0}/s" : "";
    }

    struct CellData
    {
      public string text;
      public bool alarm;
    }

    static CellData Cell(string text, bool alarm = false)
    {
      return new CellData { text = text, alarm = alarm };
    }

    static void DrawRow(string name, params CellData[] cells)
    {
      using(new EditorGUILayout.HorizontalScope())
      {
        GUILayout.Label(name, NameWidth);
        var prev = GUI.color;
        foreach(var c in cells)
        {
          GUI.color = c.alarm ? new Color(1f, 0.65f, 0f) : prev;
          GUILayout.Label(c.text, NumWidth);
        }
        GUI.color = prev;
        GUILayout.FlexibleSpace();
      }
    }

    class Trend
    {
      public int last;
      public int rising;
      public float per_sec;
      public double at;
    }

    static readonly Dictionary<string, Trend> _trends = new Dictionary<string, Trend>();

    //NOTE: sampled on a clock rather than per repaint - a repaint happens whenever the mouse moves
    //      over the window, which would make a "per second" out of nothing. True once the value has
    //      come out higher at the end of RisingAlarm windows in a row: a climb, rather than the
    //      normal sawtooth of renting and returning, and with no threshold to tune per game.
    //      The window is seconds rather than fractions on purpose - sampling faster than the value
    //      actually moves reads delta 0 half the time, and a slow leak would never be seen at all
    const double SamplePeriod = 2.0;
    const int RisingAlarm = 3;

    static bool Track(string key, int value, out float per_sec)
    {
      if(!_trends.TryGetValue(key, out var tr))
        _trends[key] = tr = new Trend { last = value, at = EditorApplication.timeSinceStartup };

      double now = EditorApplication.timeSinceStartup;
      double dt = now - tr.at;
      if(dt >= SamplePeriod)
      {
        int delta = value - tr.last;
        tr.per_sec = (float)(delta / dt);
        tr.rising = delta > 0 ? tr.rising + 1 : 0;
        tr.last = value;
        tr.at = now;
      }

      per_sec = tr.per_sec;
      return tr.rising >= RisingAlarm;
    }

    //NOTE: StackArray.Values is the pool's raw backing array - only [0, Count) are
    //      genuinely idle members; Pop() doesn't clear a slot, so anything at/beyond
    //      Count can be a stale reference to whatever was checked out from there last.
    //      vm.Fibers only lists non-detached fibers (every ScriptBHL fiber is detached,
    //      so it won't show up there) - included for completeness, not as the main source.
    static void DrawExecStats(VM vm)
    {
      var stats = new ExecStats();

      var idle_fibers = vm.fibers_pool.Stack;
      for(int i = 0; i < idle_fibers.Count; ++i)
        stats.Add(idle_fibers.Values[i].exec);

      foreach(var fiber in vm.Fibers)
        stats.Add(fiber.exec);

      foreach(var exec in vm.ScriptExecutors)
        if(exec != null)
          stats.Add(exec);

      EditorGUILayout.Space();
      GUILayout.Label("=== Exec states ===");
      GUILayout.Label($"{stats.Count} of them: pooled fibers, running fibers and script executors.",
        EditorStyles.miniLabel);

      using(new EditorGUILayout.HorizontalScope())
      {
        GUILayout.Label("", EditorStyles.miniLabel, NameWidth);
        foreach(var h in new[] { "avg", "max" })
          GUILayout.Label(h, EditorStyles.miniLabel, NumWidth);
        GUILayout.FlexibleSpace();
      }
      DrawExecRow("stack", stats.AvgStack, stats.MaxStack);
      DrawExecRow("frames", stats.AvgFrames, stats.MaxFrames);
      DrawExecRow("regions", stats.AvgRegions, stats.MaxRegions);

      GUILayout.Label("slots reserved, not how deep anything is right now: these arrays only ever grow,",
        EditorStyles.miniLabel);
      GUILayout.Label("so max is the deepest a script has been since the exec state was made.",
        EditorStyles.miniLabel);
    }

    //NOTE: only max is worth watching - it's a high water mark, so it climbing means scripts keep
    //      going deeper than they ever have, and every exec state is reserving that much from now on
    static void DrawExecRow(string name, int avg, int max)
    {
      bool growing = Track("exec." + name, max, out _);
      DrawRow(name, Cell(avg.ToString()), Cell(max.ToString(), growing));
    }

    struct ExecStats
    {
      public int Count;
      int _stackSum, _frameSum, _regionSum;
      public int MaxStack, MaxFrames, MaxRegions;

      public void Add(VM.ExecState exec)
      {
        ++Count;

        _stackSum += exec.stack.vals.Length;
        MaxStack = Mathf.Max(MaxStack, exec.stack.vals.Length);

        _frameSum += exec.frames.Length;
        MaxFrames = Mathf.Max(MaxFrames, exec.frames.Length);

        _regionSum += exec.regions.Length;
        MaxRegions = Mathf.Max(MaxRegions, exec.regions.Length);
      }

      public int AvgStack => Count > 0 ? _stackSum / Count : 0;
      public int AvgFrames => Count > 0 ? _frameSum / Count : 0;
      public int AvgRegions => Count > 0 ? _regionSum / Count : 0;
    }
  }

}
