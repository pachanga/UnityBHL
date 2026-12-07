//NOTE: the whole file is behind the define, because bhl.IProfiler itself only exists in a bhl new
//      enough to have the profiler (v3.0.0-beta41 and up). A project which hasn't turned profiling
//      on may be pinning an older bhl, and must keep compiling - so nothing here may be referenced
//      from unguarded code
#if BHL_PROFILER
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
  //NOTE: BeginSample(string) is the allocating overload, but it's the only one which takes a name
  //      decided at runtime, and a function's name is. The Unity Profiler is a development-build
  //      and Editor tool, and BeginSample compiles to nothing in a release player, so the cost
  //      lands only where profiling already costs
  public void Begin(string name, bool resumed)
  {
    UnityEngine.Profiling.Profiler.BeginSample(name);
  }

  public void End()
  {
    UnityEngine.Profiling.Profiler.EndSample();
  }
}

}
#endif
