using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace UnityBHL
{

  //NOTE: the BHL_* profiling features are compiled in or out, and the switch for them is a project
  //      wide Scripting Define Symbol. It has to be project wide: bhl and UnityBHL are each their
  //      own asmdef assembly, and an Assets/csc.rsp reaches only the predefined ones. This puts the
  //      switch next to the feature instead of in Player Settings, where it's easy to forget it's on
  internal static class ScriptingDefines
  {
    //NOTE: this reads what the next compile will see, while an #if in the caller is what the last
    //      one did - which is why Draw takes the compiled state and reports when they disagree
    public static bool IsDefined(string define)
    {
      return Current().Contains(define);
    }

    public static void Set(string define, bool on)
    {
      var defines = Current();
      if(on == defines.Contains(define))
        return;

      if(on)
        defines.Add(define);
      else
        defines.Remove(define);

      //NOTE: this is what triggers the recompile - Unity defers it until Play Mode ends
      PlayerSettings.SetScriptingDefineSymbols(Target(), defines.ToArray());
    }

    //NOTE: the toggle plus, while the define and the built code disagree, a line saying so: the
    //      section around it still shows the old state until the recompile lands, which otherwise
    //      reads as the toggle having done nothing
    public static void Draw(string define, bool compiled, string help)
    {
      bool defined = IsDefined(define);

      bool next = EditorGUILayout.ToggleLeft(define, defined);
      if(next != defined)
      {
        Set(define, next);
        defined = next;
      }

      if(defined != compiled)
      {
        EditorGUILayout.HelpBox(
          Application.isPlaying
            ? "Scripts are recompiled when you leave Play Mode - this takes effect after that."
            : "Waiting for scripts to recompile.",
          MessageType.Warning);
      }
      else if(!compiled && help != null)
        EditorGUILayout.HelpBox(help, MessageType.Info);
    }

    static List<string> Current()
    {
      PlayerSettings.GetScriptingDefineSymbols(Target(), out var defines);
      return defines.ToList();
    }

    //NOTE: the symbols are per build target, and the Editor compiles for the selected one
    static NamedBuildTarget Target()
    {
      var group = EditorUserBuildSettings.selectedBuildTargetGroup;
      //NOTE: FromBuildTargetGroup throws on Unknown rather than returning anything usable
      return group == BuildTargetGroup.Unknown
        ? NamedBuildTarget.Standalone
        : NamedBuildTarget.FromBuildTargetGroup(group);
    }
  }

}
