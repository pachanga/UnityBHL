#if !BHL_FRONT
using System.Runtime.CompilerServices;
#endif
using bhl;
using Types = bhl.Types;

namespace UnityBHL
{

#if !BHL_FRONT
  //NOTE: under #if: the reader of the bindings sources rejects `return`
  public struct TypeComponent
  {
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ClassSymbolScript Get(Types t)
    {
      return (ClassSymbolScript)t.GetIndexedType<TypeComponent>();
    }
  }

  //NOTE: a project's bindings index their Vector3 type under it for the inspector of ScriptBHL
  public struct TypeVector3
  {
  }
#endif

  //NOTE: the ":unitybhl" module; also read as a source by bhl (BHL_FRONT): straight-line code only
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

      //NOTE: optional base class of ScriptBHL classes; a literal, HOST_FIELD is not known to the reader
      var component = std.symbols.NewClassSymbolScript(module, "Component");
      ns.Define(component);
      component.Define(new FieldSymbolScript(new Origin(), "host", Types.Any));
      std.symbols.DefineVirtualMethod(component, "Awake", Types.Void);
      std.symbols.DefineVirtualMethod(component, "Update", Types.Void);
      std.symbols.DefineVirtualMethod(component, "OnDestroy", Types.Void);
      component.Setup();

      types.RegisterModule(module);

      //NOTE: global, '@startup' needs no import; a literal, VMAttrs.STARTUP is not known to the reader
      types.ns.Define(new AttrSymbol(new Origin(), "startup"));

#if !BHL_FRONT
      types.IndexType<TypeComponent>(component);
#endif
    }

    public static void RegisterEnd(Types types)
    {}
  }

}
