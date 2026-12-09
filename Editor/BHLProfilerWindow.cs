using UnityEditor;
using UnityEngine;
using bhl;

namespace UnityBHL
{

  //NOTE: the time a dump's numbers are *per*, shared by this window and VM Stats' opcode counts.
  //      Unscaled Play Mode time, so a paused editor doesn't dilute a rate
  internal static class StatsClock
  {
    //NOTE: null when there is no start to measure from - the caller says what that means for it
    //      rather than showing a figure measured from nothing
    public static string Elapsed(double since, out double secs)
    {
      secs = Time.unscaledTimeAsDouble - since;
      if(since < 0 || secs <= 0)
        return null;
      return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:F1} s of play", secs);
    }
  }

  //NOTE: separate from VM Stats, which is a live gauge of pools and exec states: this is a
  //      measurement you start, play through and read. The VM reports to it only in a build with
  //      BHL_PROFILER and only while a profiler is attached, so an unattached VM pays nothing
  public class BHLProfilerWindow : EditorWindow
  {
    Vector2 _scroll;

    [MenuItem("BHL/Profiler", priority = 22)]
    static void Open() => GetWindow<BHLProfilerWindow>("BHL Profiler");

    void OnInspectorUpdate() => Repaint();

    void OnGUI()
    {
      //NOTE: as in VMStatsWindow - GetWindow<T>(title) replaces titleContent right after creation,
      //      so setting the image once in OnEnable wouldn't survive
      titleContent.image = EditorCompiler.Icon;

      _scroll = EditorGUILayout.BeginScrollView(_scroll);

#if BHL_PROFILER
      ScriptingDefines.Draw("BHL_PROFILER", true, null);
#else
      ScriptingDefines.Draw("BHL_PROFILER", false,
        "Times what the VM runs: totals for the VM against the native code it calls, a table per " +
        "script function, or samples in the Unity Profiler timeline. The VM reports nothing until " +
        "a profiler is attached below, so this define alone costs a recompile and no speed.");
#endif

      //NOTE: the toggle above is drawn either way - switching the define is what you come here for
      //      before a session, and a VM to attach to only exists while playing
      if(!Application.isPlaying)
        EditorGUILayout.HelpBox("Attaching a profiler needs Play Mode.", MessageType.Info);
      else
        DrawProfiler();

      EditorGUILayout.EndScrollView();
    }

#if BHL_PROFILER
    //NOTE: one per VM - a ProfilerStats serves a single VM and isn't thread safe, and there may be
    //      several tracked. Held in a weak table so that keeping a VM's stats around doesn't keep
    //      the VM itself alive: VMTracker only ever refers to them weakly, and so must this
    class ProfState
    {
      public ProfilerStats stats;
      public ProfilerTotals totals;
      public string dump;
      //NOTE: when collecting started - attaching or Reset. Negative means neither has happened
      public double since = -1;
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<VM, ProfState> _prof =
      new System.Runtime.CompilerServices.ConditionalWeakTable<VM, ProfState>();

    //NOTE: in order of what they cost to run. Totals keeps a timestamp per event and no table, so
    //      it distorts the numbers far less than the per function one - it is the one to answer
    //      "is this the VM or the native code it calls" with, which is the usual first question
    static readonly string[] ProfModes = { "Off", "Totals", "Per function", "Unity Profiler" };
#endif

    //NOTE: per VM and costing nothing until switched on - the VM runs its profiled exec loop only
    //      while VM.profiler is set, so Off really is off
    void DrawProfiler()
    {
#if BHL_PROFILER
      int shown = 0;
      foreach(var item in VMTracker.Tracked)
      {
        if(!item.VM.TryGetTarget(out var vm))
          continue;
        ++shown;

        var st = _prof.GetOrCreateValue(vm);
        //NOTE: read back from the VM rather than remembered - something else may have set it
        int mode =
          vm.profiler == null ? 0 :
          vm.profiler is ProfilerTotals ? 1 :
          vm.profiler is ProfilerStats ? 2 : 3;

        EditorGUILayout.Space();
        GUILayout.Label("=== " + item.Label + " ===");
        int next = GUILayout.Toolbar(mode, ProfModes);
        if(next != mode)
        {
          if(next == 0)
            vm.profiler = null;
          else if(next == 1)
            vm.profiler = st.totals ?? (st.totals = new ProfilerTotals());
          else if(next == 2)
            vm.profiler = st.stats ?? (st.stats = new ProfilerStats());
          else
            vm.profiler = new UnityProfiler();
          //NOTE: attaching is when collecting starts, so it's as good a baseline as a Reset
          st.since = Time.unscaledTimeAsDouble;
          st.dump = null;
        }

        if(next == 1 || next == 2)
        {
          using(new EditorGUILayout.HorizontalScope())
          {
            if(GUILayout.Button("Dump"))
            {
              var span = StatsClock.Elapsed(st.since, out _);
              st.dump = (span == null ? "" : "collected over " + span + "\n")
                + (next == 1 ? st.totals.Dump() : st.stats.Dump());
            }
            if(GUILayout.Button("Reset"))
            {
              if(next == 1)
                st.totals.Reset();
              else
                st.stats.Reset();
              st.dump = null;
              st.since = Time.unscaledTimeAsDouble;
            }
          }

          //NOTE: selectable rather than logged - the dump is long and what you do with it is copy it
          if(!string.IsNullOrEmpty(st.dump))
            EditorGUILayout.SelectableLabel(st.dump, EditorStyles.textArea,
              GUILayout.ExpandHeight(true), GUILayout.MinHeight(200));
        }
        else if(next == 3)
        {
          EditorGUILayout.HelpBox(
            "Script functions are sampled into the Unity Profiler window - record there, " +
            "they appear inside VM.Tick rather than here.", MessageType.Info);
        }
      }

      if(shown == 0)
        EditorGUILayout.HelpBox("No tracked VMs to profile.", MessageType.Info);
#endif
    }
  }

}
