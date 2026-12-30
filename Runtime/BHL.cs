using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
#if !NO_UNITY
using UnityEngine;
#endif
using bhl;
using bhl.dap;

namespace UnityBHL
{

  //NOTE: purely VM-side, no compiler front-end dependency - safe to ship in a Player build
  public static class BHL
  {
    static VM _vm;
    static byte[] _lastBytecode;

    //NOTE: wrapped in VMTracker so the singleton shows up in the Control Panel by default
    static IVMFactory _factory = new VMFactory(new VMTracker(new DefaultVMCreator(), "BHL.VM"));
    public static IVMFactory Factory => _factory;

    public static VM VM
    {
      [MethodImpl(MethodImplOptions.AggressiveInlining)]
      get
      {
        if(_vm == null)
          EnsureVM();
        return _vm;
      }
    }

    public static bool IsReady => _vm != null;

    //NOTE: lets Editor tooling (e.g. ClassIntrospection) reuse the already-compiled
    //      bytecode instead of triggering its own separate compile
    public static byte[] LastBytecode => _lastBytecode;

    //NOTE: non-creating accessor, for teardown paths that shouldn't resurrect a torn-down VM
    public static bool TryGetVM(out VM vm)
    {
      vm = _vm;
      return vm != null;
    }

    //NOTE: call before anything first accesses BHL.VM (e.g. from your own BeforeSceneLoad hook)
    public static void Configure(IVMFactory factory) => _factory = factory ?? new VMFactory(new VMTracker(new DefaultVMCreator(), "BHL.VM"));

    //NOTE: plain-creator convenience, still wrapped in VMTracker/VMFactory like the default
    public static void Configure(IVMCreator creator) => Configure(new VMFactory(new VMTracker(creator ?? new DefaultVMCreator(), "BHL.VM")));

    //NOTE: public alias for Cleanup() - lets an external caller (e.g. a consumer that
    //      shares this VM singleton) force a fresh VM on next access, same as a domain
    //      reload/scene load would, without waiting for one of those to happen
    public static void Reset() => Cleanup();

    //NOTE: resets only the lazily-built state, not the injected creator config -
    //      NO_UNITY gets no auto-invoke attribute, call this manually there if needed
  #if UNITY_EDITOR
    [UnityEditor.InitializeOnLoadMethod]
  #endif
  #if !NO_UNITY
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
  #endif
    static void Cleanup()
    {
      StopAllDebugServers();
      _vm = null;
#if !UNITY_EDITOR
      //NOTE: Editor-only exclusion - EnsureVM() relies on _lastBytecode surviving
      //      Cleanup() there, either directly (domain reload off) or via
      //      TryRestoreLastEditorCompile's file fallback (domain reload on). Outside
      //      the Editor there's no such restore path, so once the VM using it is gone,
      //      holding onto the compiled bytecode blob is just unreclaimed memory until
      //      something explicitly reloads it
      _lastBytecode = null;
#endif
#if !NO_UNITY
      ScriptBHL.ClearRegistry();
#endif
      VMTracker.Clear();
      //NOTE: pooled VMs reference pre-reload Types/Symbol state - unsafe to reuse after this
      _factory.CleanVMCache();
    }

    static void EnsureVM()
    {
      if(_vm != null)
        return;

      //NOTE: MakeVM not RentVM - the singleton is always fresh; pooling is for other callers
      _vm = _factory.MakeVM();

      //NOTE: _lastBytecode is from before Cleanup() nulled _vm, if any
#if UNITY_EDITOR
      //NOTE: always wins over whatever the factory attached - this restores the freshest
      //      hot-reloaded/recompiled bytecode across a domain reload, not a fallback that
      //      should defer to a custom factory's own (likely staler) bytecode source
      if(_lastBytecode == null)
        TryRestoreLastEditorCompile();
#elif !NO_UNITY
      //NOTE: unlike the Editor restore above, this is just a convenience fallback for a
      //      Player build that didn't configure its own bytecode source - a custom
      //      IVMCreator (e.g. VMCreator wrapping its own BytecodeSource) already returning
      //      a fully-attached VM wins deliberately, so it's left alone
      if(_vm.Loader == null && _lastBytecode == null)
        TryLoadBakedBundle();
#endif

      if(_lastBytecode != null)
        AttachBytecode(_lastBytecode);
    }

    //NOTE: also used by EditorCompiler.LoadProjectConf for proj.result_file, so the two
    //      can't drift apart. Lives here since Editor references Runtime, not vice versa.
    public const string LastEditorCompilePath = "Library/BHL/bhl.bytes";

#if UNITY_EDITOR
    //NOTE: restores bytecode wiped from _lastBytecode by a domain reload, then deletes
    //      the file - a one-shot bridge for that reload, not a reusable cache (which
    //      could otherwise resurrect a stale compile or shadow a separate CLI build)
    static void TryRestoreLastEditorCompile()
    {
      try
      {
        if(File.Exists(LastEditorCompilePath))
        {
          _lastBytecode = File.ReadAllBytes(LastEditorCompilePath);
          File.Delete(LastEditorCompilePath);
        }
      }
      catch(Exception)
      {
        //NOTE: best-effort - an unreadable/missing file just means nothing to restore
      }
    }
#endif

#if !NO_UNITY && !UNITY_EDITOR
    //NOTE: best-effort, on-device counterpart to TryRestoreLastEditorCompile - a Player
    //      build that intends to load bytecode itself later (e.g. a downloaded patch, via
    //      SetBytecode) shouldn't get an exception just because EnsureVM() ran first, so
    //      a missing/misconfigured baked bundle silently means no auto-load
    static void TryLoadBakedBundle()
    {
      var settings = Settings.Instance;
      if(settings == null || string.IsNullOrEmpty(settings.bakedBundlePath))
        return;

      var resource_path = ResourcesRelativePath(settings.bakedBundlePath);
      if(resource_path == null)
        return;

      var asset = Resources.Load<TextAsset>(resource_path);
      if(asset != null)
        _lastBytecode = asset.bytes;
    }

    //NOTE: bakedBundlePath is project-relative (e.g. "Assets/Resources/bhl.bytes");
    //      Resources.Load wants it relative to a Resources folder, without the extension
    static string ResourcesRelativePath(string baked_bundle_path)
    {
      const string marker = "Resources/";
      var idx = baked_bundle_path.LastIndexOf(marker, StringComparison.Ordinal);
      if(idx < 0)
        return null;

      return Path.ChangeExtension(baked_bundle_path.Substring(idx + marker.Length), null);
    }
#endif

    //NOTE: called by EditorCompiler after every compile, or once at startup in a Player build
    public static void SetBytecode(byte[] bytes)
    {
      _lastBytecode = bytes;
      //NOTE: MakeVM directly, not EnsureVM - avoids parsing the bytecode header twice
      if(_vm == null)
        _vm = _factory.MakeVM();
      AttachBytecode(bytes);
    }

    static void AttachBytecode(byte[] bytes)
    {
      _vm.Loader = Loaders.Make(_vm.types, new MemoryStream(bytes));
    }

    //NOTE: for a Player build with no Editor driver; defaults to Resources/bhl (NO_UNITY
    //      has no Resources concept, so it requires an explicit bundle there)
    public static void LoadBakedBundle(BytecodeSource bundle = default)
    {
      if(bundle.Path2Stream == null)
      {
#if !NO_UNITY
        bundle = BytecodeSource.FromResources();
#else
        throw new Exception("LoadBakedBundle requires an explicit BytecodeSource under NO_UNITY");
#endif
      }

      using(var stream = bundle.Stream)
      using(var ms = new MemoryStream())
      {
        stream.CopyTo(ms);
        SetBytecode(ms.ToArray());
      }
    }

    //NOTE: reloads/migrates already-loaded modules, loads new ones, unloads deleted ones.
    //      Doesn't re-resolve bindings - a brand-new top-level import of a binding the
    //      original compile didn't need won't resolve until the next fresh Play session
    public static void ReloadModules(IEnumerable<string> module_names, byte[] fresh_bytecode)
    {
      if(_vm == null)
        return;

      _lastBytecode = fresh_bytecode;
      var loader = Loaders.Make(_vm.types, new MemoryStream(fresh_bytecode));
      _vm.Loader = loader;

      var to_reload = new HashSet<string>(module_names);
      foreach(var module_name in ImportsFirst(loader, to_reload))
      {
        if(!to_reload.Contains(module_name))
          continue;

        ModuleDeclared decl;
        try
        {
          //NOTE: without the VM as a resolver: it would find the types of the old version, still loaded
          decl = loader.Load(module_name, null);
        }
        catch(Exception)
        {
          decl = null;
        }

        if(decl == null)
        {
          _vm.UnloadModule(module_name);
          continue;
        }

        //NOTE: the imports not loaded yet go first: Reload doesn't load them, the module's setup fails without them
        foreach(var imported in decl.imports)
        {
          if(_vm.FindModule(imported) == null)
            _vm.LoadModule(imported);
        }

        if(_vm.FindModule(module_name) != null)
        {
          var report = _vm.Reload(new Module(decl));
          _vm.RelinkImports(module_name);
          //NOTE: they hold the old types of this module and go after it in the order
          to_reload.UnionWith(report.stale_importers);

#if !NO_UNITY
          foreach(var script in ScriptBHL.GetByModule(module_name))
            script.MigrateInstance();
#endif
        }
        else
        {
          _vm.LoadModule(module_name);
        }
      }
    }

    //NOTE: every module loaded from the bytecode, not only the ones of live ScriptBHLs: what they import may have
    //      changed as well
    public static void ReloadAllModules(byte[] fresh_bytecode)
    {
      if(_vm == null)
        return;

      var module_names = new HashSet<string>();
      foreach(var module_name in Loaders.Make(_vm.types, new MemoryStream(fresh_bytecode)).Entries.Keys)
      {
        if(_vm.FindModule(module_name) != null)
          module_names.Add(module_name);
      }
#if !NO_UNITY
      //NOTE: the deleted ones, they aren't in the bytecode
      module_names.UnionWith(ScriptBHL.RegisteredModules);
#endif
      ReloadModules(module_names, fresh_bytecode);
    }

    //NOTE: a type of an import is resolved when the importer is reloaded, so the import must be the new one by then.
    //      Of modules which import each other one still gets the old types
    static List<string> ImportsFirst(ModuleLoader loader, HashSet<string> changed)
    {
      var sorted = new List<string>();
      var visited = new HashSet<string>();

      void Visit(string name)
      {
        if(!visited.Add(name))
          return;
        var loaded = changed.Contains(name) ? null : _vm.FindModule(name);
        var imports = loaded != null ? loaded.decl.imports : loader.Load(name, null)?.imports;
        if(imports != null)
        {
          foreach(var imported in imports)
            Visit(imported);
        }
        sorted.Add(name);
      }

      foreach(var name in changed)
        Visit(name);
      foreach(var name in loader.Entries.Keys)
      {
        if(_vm.FindModule(name) != null)
          Visit(name);
      }
      return sorted;
    }

    //NOTE: one DAP server per VM - ConditionalWeakTable so a torn-down VM's session is
    //      collected along with it rather than leaking
    static readonly ConditionalWeakTable<VM, DebugSession> _debugSessions = new ConditionalWeakTable<VM, DebugSession>();

    //NOTE: polled every ~50ms while AttachDebugServer(waitForClient: true) blocks; return
    //      false to abort. Null blocks indefinitely instead of polling.
    public static Func<bool> OnDebuggerWaiting;
    public static Action OnDebuggerWaitDone;

    public static bool IsDebugSessionActive => GetDebugServer(_vm)?.IsConnected ?? false;
    public static bool IsDebugPaused => GetDebugServer(_vm)?.IsPaused ?? false;

    //NOTE: a player needs BHL_DEBUGGER defined - since bhl 3.0.0-beta38 the VM only calls into the
    //      debugger under UNITY_EDITOR or BHL_DEBUGGER, and StartListening throws without one rather
    //      than listening for breakpoints which would never fire. The editor defines UNITY_EDITOR itself
    public static DebugSession AttachDebugServer(VM vm, int port, bool waitForClient = true)
    {
      if(vm == null)
        return null;

      StopDebugServer(vm);

      var session = new DebugSession(vm);
      _debugSessions.Add(vm, session);
      session.Server.StartListening(port);

      if(waitForClient)
      {
        if(OnDebuggerWaiting != null)
        {
          while(!session.WaitForClient(50) && OnDebuggerWaiting()) {}
          OnDebuggerWaitDone?.Invoke();
        }
        else
          session.WaitForClient();
      }

      return session;
    }

    public static DebugSession GetDebugServer(VM vm)
    {
      if(vm == null)
        return null;
      _debugSessions.TryGetValue(vm, out var session);
      return session;
    }

    public static void StopDebugServer(VM vm)
    {
      if(vm == null)
        return;

      if(_debugSessions.TryGetValue(vm, out var session))
      {
        session.Stop();
        _debugSessions.Remove(vm);
      }
    }

    public static void StopAllDebugServers()
    {
      if(_vm != null)
        StopDebugServer(_vm);

      foreach(var item in VMTracker.Tracked)
        if(item.VM.TryGetTarget(out var vm))
          StopDebugServer(vm);
    }

    //NOTE: thin wrapper - bhl.dap.BHLDebugServer itself doesn't track connected/paused
    //      state, just fires OnPause/OnResume
    public class DebugSession
    {
      public readonly BHLDebugServer Server;
      public bool IsConnected { get; private set; }
      public bool IsPaused { get; private set; }

      public DebugSession(VM vm)
      {
        Server = new BHLDebugServer(vm);
        Server.OnPause = () => IsPaused = true;
        Server.OnResume = () => IsPaused = false;
      }

      public bool WaitForClient(int timeout_ms = System.Threading.Timeout.Infinite)
      {
        IsConnected = Server.WaitForClient(timeout_ms);
        return IsConnected;
      }

      public void Stop()
      {
        Server.Stop();
        IsConnected = false;
        IsPaused = false;
      }
    }
  }

}
