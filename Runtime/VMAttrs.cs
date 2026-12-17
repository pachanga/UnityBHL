using System;
using System.Collections.Generic;
using bhl;

namespace UnityBHL
{

  //NOTE: for the host calling the functions a script marks with an attribute, e.g. '@startup':
  //      which functions these are is up to the scripts, the host knows only the attribute and
  //      what it passes to them
  public static class VMAttrs
  {
    //NOTE: the functions of all the modules having '@attr_name', the ones declared in a class are
    //      not among them. Loads the modules they are in and no other. False when the modules
    //      can't be told without loading them all: the scripts are compiled by bhl older than
    //      v3.0.0-beta55 or the VM has a loader of its own
    public static bool TryFindFuncsWithAttr(this VM vm, string attr_name, List<FuncSymbolScript> funcs)
    {
      var names = new List<string>();
      if(!(vm.Loader is ModuleLoader loader) || !loader.TryFindModulesWithAttr(attr_name, names))
        return false;

      foreach(var name in names)
      {
        if(!vm.LoadModule(name, out var module))
          throw new Exception($"No BHL module '{name}'");

        module.ns.ForAllLocalSymbols(s =>
        {
          if(s is FuncSymbolScript fs && fs.scope is Namespace && HasAttr(fs, attr_name))
            funcs.Add(fs);
        });
      }
      return true;
    }

    //NOTE: calls each function having '@attr_name' with args. A function which can't take them
    //      is not called, on_error gets why. As vm.Execute does, takes over a reference of each
    //      of args. False is of TryFindFuncsWithAttr: nothing is called
    public static bool TryExecuteFuncsWithAttr(this VM vm, string attr_name, StackList<Val> args, Action<string> on_error)
    {
      var funcs = new List<FuncSymbolScript>();
      bool found = vm.TryFindFuncsWithAttr(attr_name, funcs);

      foreach(var fs in funcs)
      {
        if(!fs.TryGetArgsInfo(args, out var args_info, out var error))
        {
          on_error($"'@{attr_name}' function is not called: {error}");
          continue;
        }
        //each call takes over a reference
        for(int i = 0; i < args.Count; ++i)
          args[i].RetainData();
        vm.Execute(fs, args_info, args);
      }

      for(int i = 0; i < args.Count; ++i)
        args[i].ReleaseData();
      return found;
    }

    //NOTE: '@startup' on a function of any script: the game calls it once it has started.
    //      Declared by the package's own bindings (UnityBindings), in the global namespace:
    //      a project gets it by including the package's bhl.proj in its own
    public const string STARTUP = "startup";

    public static bool TryExecuteStartupFuncs(this VM vm, StackList<Val> args, Action<string> on_error)
    {
      return vm.TryExecuteFuncsWithAttr(STARTUP, args, on_error);
    }

    static bool HasAttr(Symbol s, string attr_name)
    {
      if(s.attrs != null)
        foreach(var a in s.attrs)
          if(a.name == attr_name)
            return true;
      return false;
    }
  }

}
