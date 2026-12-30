# BHL for Unity

Unity integration for [BHL](https://github.com/bitdotgames/BHL): attach BHL script classes to
GameObjects via `ScriptBHL`, with hot reload of edited `.bhl` files while in Play Mode.

## Requirements

- Unity 2021.3+
- The `com.bitgames.bhl` package (BHL core)

## unitybhl.Component (optional base class)

`unitybhl.Component` (of the `:unitybhl` module of this package: registered by the generated `entry.cs`, or by `VMCreator` given no bindings)
declares an optional base class with virtual no-op `Awake`/`Update`/`OnDestroy` methods. Extending
it isn't required - `ScriptBHL` detects the methods by name either way - but it makes them
IDE/LSP-discoverable and gives the lifecycle methods an explicit, overridable contract:

```bhl
import ":unitybhl"

class MyScript : unitybhl.Component
{
  override func Update() { ... }
}
```

The module has nothing else: no `GameObject`, `Transform` or `Vector3`. The types of Unity come
from the bindings of the project or of a package of Unity bindings, each type declared in one
place with all its members. What connects them to a script component is its `host` field, the
`ScriptBHL` it is attached to, opaque to a script and read by bindings:

```csharp
// a binding taking a script component, e.g. 'GameObject GameObjectOf(unitybhl.Component c)'
if(ScriptBHL.TryGetHost(vm, instance, out var host))
  go = host.gameObject;
```

## The `@startup` attribute

A function tagged `@startup`, in any script, is called by the game once it has started - a place
for the fixes delivered with the scripts. The attribute is declared by the package: the project
includes the package's `bhl.proj` in its own (`"includes" : ["<path>/unitybhl/bhl.proj"]`) and
calls the functions when it is ready, with whatever they are to take:

```csharp
var args = new StackList<Val>(Types_IFactory.ToVal(factory));
if(!vm.TryExecuteStartupFuncs(args, error => Debug.LogError(error)))
  Debug.LogError("the scripts are compiled by bhl older than v3.0.0-beta55");
```

```bhl
@startup
func FixSomething(IFactory factory) { ... }
```

A function which can't take the arguments is not called and reported through the callback.
`vm.TryFindFuncsWithAttr(name, funcs)` and `vm.TryExecuteFuncsWithAttr(name, args, on_error)` do the
same for any attribute. Needs bhl v3.0.0-beta56.

## BhlTask

C# functions bound as BHL coroutines without hand written coroutine classes: an async static function returning
`BhlTask` or `BhlFinallyTask`, whose awaits run in
the ticks of the BHL call awaiting it and are cancelled with it. A separate asmdef
`BitGames.BhlTask` (namespace `BitGames.BHL`) with a Roslyn analyzer; `ToBhlTask(UniTask)` only when
the project has UniTask. Details: [Documentation~/bhltask.md](Documentation~/bhltask.md).

## Bindings generator

`Tools~/bindgen` makes BHL bindings from C# sources by parsing them, without compiling. The editor runs the same
generator in-process: on a change of a source and by **Generate Bindings** of the Control Panel. The cheat sheet of
the attributes and the types is [Documentation~/bindings.md](Documentation~/bindings.md), the attributes themselves
are in `Runtime/BhlBindAttribute.cs`.

### Config

`bhl_bindgen.json` next to `bhl.proj`:

| Field | What |
|---|---|
| `sources` | globs of the C# sources, `!` excludes (e.g. the generated code); the declarations are found in them too |
| `result_dir` | where the bindings are written |
| `namespace`, `register_class` | the namespace and the class of the output, the project registers it |
| `entry_class` | optional: the `IUserBindings` class generated into `entry.cs`, it registers the package's `UnityBindings`, the configs it includes and the config |
| `imports` | the `using`s of the output |
| `custom_rw` | the value types kept in `Val` by the project's `Val.Encode` / `Decode` |
| `decls_namespace` | the C# namespace of the declarations, see «Namespaces» |
| `includes` | the configs of other bindings it uses, see «Includes» |

The main output file `register.cs` starts with `//dep: <path>` lines, the files it's made of relative to the config:
the editor regenerates the bindings when one of them changes, `bindgen_inputs()` of the PHP helpers reads them too
(«From PHP and a shell»).

Each class has `Types_<Class>` in the output's namespace: `Value`, its BHL type; `ToVal(v)`, the `Val` of a native
value typed as the class, e.g. the args of a BHL function called from C#: `Types_Unit.ToVal(unit)` rather than
`Val.NewObj(unit, Types_Unit.Value)`; `FromVal(val)`, the native value of a `Val`, e.g. a result. A `CustomRW` one is
encoded and decoded. Static rather than extensions: an object may be passed as several classes (its interfaces).

### The tool

The release zip `unitybhl.zip` of a version tag (`.github/workflows/release.yml`) has the tool prebuilt in
`Tools~/bindgen/dist` (`Tools~/bindgen/dist.sh`, not in git). A project taking the package from it needs only the
.NET 8 runtime:

```json
"dist": { "url": "https://github.com/pachanga/UnityBHL/releases/download/v<version>/unitybhl.zip", "type": "zip" }
```

From the tag's archive or a checkout the tool is built from the sources (.NET 8 SDK) when it's older than them; the
env var `BHL_BINDGEN_REBUILD=1` makes it so with `dist/` too.

### From PHP and a shell

`bin~/bindgen.inc.php` runs the tool and knows its config, no dependencies; composer loads it (`autoload.files` of
`composer.json`). A project defining the package inline (`"type": "package"` with the `dist` above) copies `autoload`
and `bin` of `composer.json` into its definition: composer reads that one, not the package's.

| Function (namespace `UnityBHL`) | What |
|---|---|
| `bindgen_run($conf)` | Generates the bindings of the config (throws when the tool fails), the output is written only if it changed; `bindgen_exec($args)` - the tool with any args, the exit code |
| `bindgen_dll()` | The tool to run: the prebuilt `dist/`, else built from the sources by `bindgen_build_tool()` |
| `bindgen_conf_files($conf)` | The config and the ones it includes, recursively, the included ones first |
| `bindgen_source_files($conf)` | The files of the `sources` globs of them as the generator reads them, sorted; `bindgen_sources_hash($conf)` - of the list |
| `bindgen_last_output($conf)` | `register.cs` of the config and its `//dep:` files |
| `bindgen_inputs($conf)` | What the output is made of, e.g. for the staleness of a BHL build: the configs, the tool, the `//dep:` files of the last outputs; a new file with bindings is seen by the next run |

The tool's functions take an optional tool dir, `Tools~/bindgen` of the package by default.

`bin~/bhl-bindgen` is the shell's: composer installs it into `vendor/bin`, the args go to the tool.

```sh
composer/vendor/bin/bhl-bindgen bhl_bindgen.json            # php in PATH
php composer/vendor/bin/bhl-bindgen bhl_bindgen.json --watch
```

The check of the PHP: `php Tests~/bindgen_php/bindgen_test.php`.

### Functions

```csharp
static partial class Script
{
  [BhlBind] public static void Vibrate(float power = 1f) { .. }   // BHL name = C# name
  [BhlBind("Shake")] public static void DoShake(VM vm) { .. }      // another BHL name; a first VM gets exec.vm
  [BhlBind] public static void Later(VM.ExecState exec,            // a first VM.ExecState gets the call's exec
    [BhlType(typeof(Action))] VM.FuncPtr fn) { .. }                // a func argument as is
}

// or by a declaration (in any of the sources), for code you can't or don't want to annotate
[BhlBind(typeof(Script), nameof(Script.Vibrate))] interface HapticsDecls {}
```

A function returning `BhlTask` / `BhlFinallyTask` is a coroutine (see BhlTask above).

### Classes

A class is declared by an interface: `[BhlClass(typeof(T))]` (static methods: `[BhlStatic]`, operators: `[BhlOp]`,
value types: `Pod`, `CustomRW`, a generated codec: `AutoCodec`), an interface by `[BhlInterface]`. It's named in BHL as the declaring interface, or by
the name given first (`[BhlClass("UnityObject", typeof(UnityEngine.Object))]`). The parent class and the interfaces
are the declaring interface's bases when they're declarations too, else `Parent`, `Implements`, `Inherits` name them
(declared elsewhere, e.g. by meta). A static method with a body is bound as a method of the class: of the native
type first, a method on it, else a static one.

```csharp
namespace Game.Bind.Decls
{
[BhlClass(typeof(UnityEngine.PlayerPrefs))]
interface PlayerPrefs
{
  [BhlStatic] int GetInt(string key, int defaultValue = 0);   // PlayerPrefs.GetInt(..) in BHL
}

[BhlClass("UnityObject", typeof(UnityEngine.Object))]
interface UnityObjectDecl
{
  [BhlOp("==")] bool Equals(UnityEngine.Object self, UnityEngine.Object v);   // a == b, the C# operator
}

[BhlClass(typeof(Game.BattleGame))]
interface BattleGame
{
  static void AddTask(Game.BattleGame self, VM.ExecState exec, [BhlType(typeof(Action))] VM.FuncPtr fn)
    => self.AddTask(exec.Spawn(fn));                          // battle_game.AddTask(fn) in BHL
}

[BhlClass(typeof(Game.UIPlate), Parent = "UIChip")]   // UIChip is declared elsewhere
interface UIPlate {}

[BhlClass(typeof(Game.UIBarrier))]
interface UIBarrier : UIPlate {}                        // UIPlate is a declaration: the parent class
}
```

In a namespace of their own the declarations don't hide the native types they're named after; there `typeof(..)` of
such a type is qualified.

### Coroutine classes

A hand written coroutine is declared by its own class, `[BhlCoroutine] partial class <Name>`: the arguments are the
parameters of its `Init([VM.ExecState exec, ]..)`, the result is the `out` parameters of its `bool Exec(out T result)`
(several are a tuple), or `Returns = typeof(T)` for `void Exec(VM.ExecState exec)`, which pushes it itself. Without
`exec` (`bool Exec([out T result])`, `Cleanup()`) it's callable from C# as is. A new coroutine is better a `BhlTask` function.

### Types

Types are named in BHL as in C#, a `[BhlClass]` names its native type, `bhl.IType` is BHL's `Type`. A non-generic
`IList` is `[]any`, `IList<T>` an array of `T` (a field may be a `List<T>` too). A returned list may be a `RefcList<T>`,
the pooled list of bhl: the type tells a C# caller the reference is its own (`using var l = Script.Range(3)`), BHL
takes it over; a parameter or a field is `IList<T>`. An `IDictionary<string, T>` of a builtin `T` (`float`,
`int`, `string`, `bool`, ..) is BHL's `[string]T` (a field may be a `Dictionary<string, T>` too) and follows the list
rules below: a returned one or a field read gives the script the C# dictionary itself, a field assigned gets a new
dictionary. A parameter gets a C# dictionary as it is and a script's map as a copy, so what the function writes to that
copy doesn't reach the script. `[BhlType("Name")]` on a parameter, a
return (`[return: BhlType("IList")]`) or a `[BhlClass]` property makes it the BHL class `Name` instead, e.g. a type
declared elsewhere under another name (`[BhlType("M3FInt")] FInt time`).

A list crosses the boundary by three rules (BHL `docs/csharp-bindings.md`, "Native lists"):

- **Out of C# is live.** A list a function returns or a field gives is the C# list itself: a script which adds to it
  or sets an item changes the C# object.
- **Into a field is a copy.** Assigning an array to a list field copies it into a new list: the list the field had is
  left as it was, and what the script does to its array afterwards doesn't reach the field. A field kept as `IList<T>`
  which holds a list of a class other than `List<T>` is the exception: that list is updated in place.
- **A parameter is borrowed for the call.** The function may read and write its `IList<T>`, a script's array is changed
  through it. The list is released after the call (a script's array comes as a pooled view of it), so a function which
  keeps the list copies it.

A type which isn't a `[BhlClass]` must be declared in the `sources`, else it's an error: an enum of a generated source
not generated yet would be bound as a class otherwise.

### Namespaces

A BHL name may be in a namespace, `[BhlBind("LM3.UIRefresh")]`, `[BhlClass("LM3.Chip", typeof(..))]`: the symbol is
defined in the nested namespaces (`types.ns.Nest("LM3")`) and referred to by the full name; a C# identifier made of it
has `_` for `.`: `Types_LM3_Chip`, `Script.LM3_Chip_<Method>`.

With `decls_namespace` (e.g. `"Game.Bind.Decls"`) a declaration in a C# namespace under it is in the BHL namespace of
the rest: `[BhlClass(typeof(T))] interface Chip` in `Game.Bind.Decls.LM3` is `LM3.Chip`, the functions of a
`[BhlBind(typeof(T), ..)]` interface there are `LM3.<Name>`; an explicit name is kept as is.

### Includes

`includes` names the configs of other bindings it uses, e.g. of a package: `"includes": ["../Packages/M3/bhl_bindgen.json"]`.
Each is generated to its own `result_dir` with its own `register_class` (the generated halves of its `[BhlCoroutine]`
classes are in its assembly, next to the hand written ones), the project registers each. Their declarations are known
to the including config (classes, value types, parents and interfaces across them), not the other way round. One run
generates them all. A native list or map type (`List_<T>`, `Map_string_<T>`) an included config defines is used as is,
not defined again.

A host without Unity (a console application, a server) running the scripts of the game needs the declarations of all their
bindings, in the same order. The outputs which need Unity are compiled there in a C# project of their own with `BHL_FRONT`:
only the declarations are left, a call of such a native throws `NotImplementedException` with its name.

A native type may be named by classes of different configs, e.g. `UnityEngine.Vector3` as `Vector3` by the project and
as `M2Vector3` by a package: a config's own name is used, else the one of the config it includes. Where a signature
needs the other name, `[BhlType("M2Vector3")]` on the parameter or `[return: BhlType("M2Vector3")]`. Within one config
a native type has one name.

## Editor tools

- **BHL/Control Panel** - compile status, errors, settings (`bhl.proj` and `bhl_bindgen.json`, editable in place), auto-compile
  toggle; **Generate Bindings** when the project has `bhl_bindgen.json` next to bhl.proj (they're regenerated on changes by
  themselves too).
- **BHL/Recompile** - clean compile and baking a bytecode bundle for
  Player builds.
- **BHL/Force Recompile** - like Recompile, but bypasses the compile cache.
- **BHL/VM Stats** - Play-Mode-only pool/exec stats for every `VMTracker`-tracked VM.
- **BHL/About** - package description and UnityBHL/BHL versions.
- **Module and function pickers** for tools: `BHLModuleBrowser.DrawModuleField` / `DrawFuncField` (and the
  `[BHLModuleField]` / `[BHLFuncField]` attributes) - fuzzy completions, best first (`tm3p` - `test_m3_perf`), Up / Down move
  the highlighted one, Enter takes it, red when the name doesn't resolve; `func_pattern` narrows the functions (e.g. `func ...([]string ...)`).
  They search the project's bhl.proj, or another one: `proj: BHLModuleBrowser.LoadProj(path)`.

## License

MIT - see [LICENSE](LICENSE).
