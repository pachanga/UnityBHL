#if !BHL_FRONT
using System.Runtime.CompilerServices;
#endif
using bhl;
using Types = bhl.Types;

namespace UnityBHL
{

#if !BHL_FRONT
  //NOTE: a handle of a type - the symbol can't be a static, a compile, the VM and the Class
  //      picker each have their own Types. Guarded since the reader parses every method body
  //      here and rejects `return` anywhere
  public struct TypeComponent
  {
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ClassSymbolScript Get(Types t)
    {
      return (ClassSymbolScript)t.GetIndexedType<TypeComponent>();
    }
  }

  //NOTE: the package declares no type for UnityEngine.Vector3, the bindings having one put it
  //      here, types.IndexType<TypeVector3>(..): a script field of this type is then offered
  //      by the inspector of ScriptBHL, FieldValue.Vector3ToVal makes its value
  public struct TypeVector3
  {
  }
#endif

  //NOTE: registers a ":unitybhl" module - BHL scripts `import ":unitybhl"`, the namespace is
  //      unitybhl. Only what attaches a script to the engine is here, no types of Unity:
  //      those are of the packages of Unity bindings (":unity"..) or of the project, each type
  //      declared in one place with all of its members. Such bindings get from a script
  //      component to its Unity one by ScriptBHL.TryGetHost(..).
  //      The file is also read as a declarations source by bhl's CsSourceBindings (bhl.proj's
  //      `bindings_sources`), so the LSP and the CLI - which never load the Unity assembly - can resolve
  //      that import. They parse it with BHL_FRONT defined and interpret the entry alone, and only
  //      straight-line code is allowed: no control flow, no `return` anywhere in the file. So
  //      everything which touches Unity or returns a value lives under `#if !BHL_FRONT`, and what's
  //      left is the declarations with their native bodies omitted - the same shape bindgen emits.
  //      The getter and the setter of a native field are the exception, they stay in sight: the
  //      reader doesn't look into a delegate, only notes that it's there - a field without them
  //      can't be read or written by a script
  public static partial class UnityBindings
  {
    //NOTE: the field of a script component holding the ScriptBHL it's attached to
    public const string HOST_FIELD = "host";

    //NOTE: the entry of a project with no bindings of its own, a generated entry calls the two below
    public static void Register(Types types)
    {
      RegisterBegin(types);
      RegisterEnd(types);
    }

    public static void RegisterBegin(Types types)
    {
      var module = new ModuleDeclared(":unitybhl");
      var ns = module.ns.Nest("unitybhl");

      //NOTE: optional base class for ScriptBHL classes - Awake/Update/OnDestroy are virtual
      //      no-op stubs, override only what you need; ScriptBHL's own duck-typed field/method
      //      detection also works without extending this, so it's not required.
      //      'host' is the ScriptBHL the instance is attached to, opaque to a script: bindings
      //      take a component and read it, ScriptBHL.TryGetHost(..). A literal, HOST_FIELD is
      //      not known to the reader of this file
      var component = std.symbols.NewClassSymbolScript(module, "Component");
      ns.Define(component);
      component.Define(new FieldSymbolScript(new Origin(), "host", Types.Any));
      std.symbols.DefineVirtualMethod(component, "Awake", Types.Void);
      std.symbols.DefineVirtualMethod(component, "Update", Types.Void);
      std.symbols.DefineVirtualMethod(component, "OnDestroy", Types.Void);
      component.Setup();

      types.RegisterModule(module);

      //NOTE: not of the module: '@startup' needs no import, see VMAttrs.TryExecuteStartupFuncs.
      //      A literal, VMAttrs.STARTUP is not known to the reader of this file
      types.ns.Define(new AttrSymbol(new Origin(), "startup"));

#if !BHL_FRONT
      types.IndexType<TypeComponent>(component);
#endif
    }

    public static void RegisterEnd(Types types)
    {}
  }

}
