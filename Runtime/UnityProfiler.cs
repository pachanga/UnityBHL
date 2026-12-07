//NOTE: the whole file is behind the define, because bhl.IProfiler itself only exists in a bhl new
//      enough to have the profiler (v3.0.0-beta42 and up, where Begin takes a ProfilerSample).
//      A project which hasn't turned profiling on may be pinning an older bhl, and must keep
//      compiling - so nothing here may be referenced from unguarded code
#if BHL_PROFILER
using System.Collections.Generic;
using bhl;

namespace UnityBHL
{

//NOTE: a bhl.IProfiler which puts BHL's own functions on the Unity Profiler timeline, so a script
//      shows up next to the engine work around it instead of inside one opaque VM.Tick sample:
//      vm.profiler = new UnityProfiler(). The VM only calls it in a build with BHL_PROFILER, which
//      is a scripting define the project adds - without it the VM has no 'profiler' field at all
//      and this class is never reached.
//      Samples are closed when a fiber suspends and reopened when it resumes, so every Begin is
//      matched by an End within the same VM.Tick() - which is what the Unity Profiler requires
public class UnityProfiler : IProfiler
{
  //NOTE: a sample carries nothing but its name, so the kind has to be part of it - a box in the
  //      timeline otherwise can't say whether it's script or the C# behind a binding. The words
  //      are ProfilerStats.Dump()'s own, so the two displays read the same, and they go in front
  //      so that typing 'native:' in the Profiler's search box filters to the bindings
  static readonly string[] Prefixes = { "bhl:", "bhl:", "native:", "coro:" };

  //NOTE: prefixing allocates a string, and this is called once per function call - so each name is
  //      joined once and kept. Keyed per kind because the same name can be both (a script function
  //      and a native one may share one), which is the same reason bhl keys its own entries so
  readonly Dictionary<string, string>[] _labels = new Dictionary<string, string>[Prefixes.Length];

  //NOTE: BeginSample(string) is the allocating overload, but it's the only one which takes a name
  //      decided at runtime, and a function's name is. The Unity Profiler is a development-build
  //      and Editor tool, and BeginSample compiles to nothing in a release player, so the cost
  //      lands only where profiling already costs
  public void Begin(string name, ProfilerSample kind)
  {
    UnityEngine.Profiling.Profiler.BeginSample(Label(name, kind));
  }

  public void End()
  {
    UnityEngine.Profiling.Profiler.EndSample();
  }

  string Label(string name, ProfilerSample kind)
  {
    int i = (int)kind;
    //NOTE: a kind this build doesn't know about still has to draw something
    if(i < 0 || i >= Prefixes.Length)
      return name;

    var map = _labels[i] ?? (_labels[i] = new Dictionary<string, string>());
    if(!map.TryGetValue(name, out var label))
      map[name] = label = Prefixes[i] + name;
    return label;
  }
}

}
#endif
