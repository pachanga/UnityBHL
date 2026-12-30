# C# → BHL bindings (bindgen)

A cheat sheet. The generator is `Tools~/bindgen` (the editor runs it too), the attributes are in
`Runtime/BhlBindAttribute.cs`, details in the README, «Bindings generator».

## Config `bhl_bindgen.json` (next to `bhl.proj`)

| Field | What |
|---|---|
| `namespace`, `register_class` | the C# namespace and class of the output: the project calls `RegisterBegin(types)` / `RegisterEnd(types)` |
| `entry_class` | optional: `entry.cs` with an `IUserBindings` class of that name is generated for the config bindgen is run on, its `Register(types)` calls `RegisterBegin` / `RegisterEnd` of the package's own `UnityBindings` (`:unitybhl`), of every config it includes and of the config (in that order), so the project has no registration code of its own; a hand-written entry makes the `UnityBindings` calls itself |
| `sources` | `dir/*.cs`, `dir/**/*.cs`; `!glob` excludes (the generated code) |
| `result_dir` | where it's written (gitignored); `register.cs` starts with `//dep:` lines, what it's made of |
| `imports` | the `using`s of the output |
| `custom_rw` | the types marshalled by `Val.Encode/Decode`, declared elsewhere |
| `decls_namespace` | the C# namespace of the declarations: `<it>.Geo` → the BHL namespace `Geo` |
| `includes` | the configs of other bindings (a package's): their own `result_dir`, their declarations are known here |
| `module` | a native module the bindings are defined in instead of the global one: a script sees them after `import "<module>"`, as BHL's own `:std`. The name starts with a colon, which tells a native module from a script file, then a vendor and the module: `:bitgames:reflect`; bindings of other configs still name its classes |

`Types_<Class>` of the output: `Value`, its BHL type; `ToVal(v)`, the `Val` of a native value typed as the class;
`FromVal(val)`, the native value of a `Val` (encoded and decoded if `CustomRW`).

Each generated symbol's `Origin` is its C# declaration: go to definition of the BHL LSP jumps to the `[BhlBind]`
method, the `[BhlCoroutine]` class, the `[BhlClass]` declaration or its member (bhl 3.0.0-beta25+). Only the BHL
front and the editor get it (`#if BHL_FRONT || UNITY_EDITOR`): a player shares `BindConv.NoOrigin`, no paths in it.

## Functions

```csharp
static partial class Script
{
  [BhlBind] public static int Add(int a, int b = 2) => a + b;          // Add, the defaults as in C#
  [BhlBind] public static void Move([BhlDefault("Pos.None")] Pos to) {}  // a default which isn't a C# constant
  [BhlBind("LM3.Refresh")] public static void Refresh(VM vm) {}        // a name and a namespace; a first VM gets exec.vm
  [BhlBind] public static void Later(VM.ExecState exec,                // a first VM.ExecState gets exec
    [BhlType(typeof(Action)), BhlCoroutine] VM.FuncPtr fn) {}          // a func: its BHL type, released after the call
  [BhlBind] public static async BhlTask<int> Wait(float sec) { .. }    // a coroutine (BhlTask, BhlFinallyTask)
  [BhlBind] [return: BhlType("IList")] public static IList ToIList(Val v) => ..; // the IList class, not []any
  [BhlBind] [return: BhlType("T")]                                     // generic in BHL: var w = UIFind<ShopWindow>()
  public static Window UIFind([BhlTypeParam] System.Type type) => ..;  // type is the C# type of T
}

[BhlBind(typeof(Script), nameof(Script.Add))] interface Funcs {}        // by a declaration, no attribute on the method
[BhlBind(typeof(Helpers), Except = new[] { nameof(Helpers.X) })] interface All {}  // all the static ones
```

`[BhlTypeParam]` (`[BhlTypeParam("K")]` for a name other than `T`) replaces a `Type` argument and a cast of the
result: the object returned is checked to be a `T`, null is fine. The parameter is a `System.Type`, calling it for a `T`
without a C# type (`int`, a script's class) fails, or a `bhl.IType`, which is any type. A result being a `T` is a class or a `Val`. C# generic
methods can't be bound. When a script has the type in a variable, bind a second function with a plain `bhl.IType`:
`[BhlBind] public static Window UIFindByType(bhl.IType type) => UIFind(((bhl.INativeType)type).GetNativeType());`. Needs a bhl version with generics.

## Classes

```csharp
namespace Game.Bind.Decls                       // decls_namespace: the interface's name is the BHL name
{
[BhlClass(typeof(Game.Unit),                    // the native type; qualify one named as the interface
  nameof(Game.Unit.Hp),                        // a member of the type from the sources: a field, a property, a method
  New = true)]                                 // BHL may new / {..}
interface Unit : Actor, IDamageable             // the bases are declarations: the parent and the interfaces
{
  Vector3 pos { get; set; }                     // a field; { get; } is read only
  [BhlNative("transform.childCount")] int kids_count { get; }  // another native name or an expression
  [BhlNative("Kill")] void Die(bool fx = true); // a method on the object
  [BhlStatic] int Total();                      // a static one: Unit.Total()
  [BhlOp("+")] Unit Merge(Unit a, Unit b);      // a method and an operator (the C# operator)
  IList<Unit> squad { get; set; }               // an array (a field may be a List<T>)

  // a static method with a body: of the native type first, a method on it (u.FindNear(5)); else a static one
  static Game.Unit FindNear(Game.Unit self, float radius) => Game.World.Near(self, radius);
  static Game.Unit Spawn(int hp) => new Game.Unit(hp);  // Unit.Spawn(10)
  private static int Clamp(int v) => v < 0 ? 0 : v;    // a private method or a const: for the bodies, not bound
}
}
```

| `[BhlClass]` argument | What |
|---|---|
| `"Name"` first | the BHL name instead of the interface's (`"LM3.Chip"`, with a namespace) |
| `Parent = ".."`, `Implements = new[] {..}` | the parent / the interfaces declared elsewhere (meta, another config) |
| `Pod = true` | a boxed value type: a changed copy is written back |
| `CustomRW = true` | a value type kept in the `Val` itself by the project's `Encode/Decode` (`Encode` sets `dv.type`) |
| `AutoCodec = true` | with `CustomRW`: `Encode`, `Decode` and `ToVal` are generated, see below |

A small value type is kept in the `Val` itself (its 4 numbers) with a generated codec:

```csharp
[BhlClass(typeof(Game.Pos), New = true, CustomRW = true, AutoCodec = true)]
interface Pos
{
  int x { get; set; }     // the layout: the { get; set; } properties without [BhlNative], a Val number each
  int y { get; set; }
  Game.Pos to_left { get; }
}
```

The output's `<register_class>_Codecs` has `Encode`, `Decode` and `ToVal` of the native type. The properties are bool,
numbers and enums (`long` and `ulong` are kept as bits), at most 4. The native type may be out of the sources
(`UnityEngine.Vector3`); when it's in them, each of its non-private instance fields must be such a property and
writable, else it's an error: its value would be lost in the `Val`. A private field isn't seen, it's lost.

Constructors, `new Unit("orc", 7)` in BHL (needs bhl `3.0.0-beta51`):

```csharp
[BhlClass(typeof(Game.Unit), New = true)]       // New = true: 'new Unit' and '{..}', the one without arguments
interface Unit
{
  [BhlCtor] void New(string name, int hp);      // the native constructor of these arguments: new Game.Unit(name, hp)
  [BhlCtor] void New(Game.UnitConf conf);       // an overload, the name means nothing
  [BhlCtor] static Game.Unit Clone(Game.Unit other) => other.Copy();  // made by the body, for what isn't a constructor
}
```

The native object is made once, by the constructor picked - `New = true` is then just the one without arguments, and
a type without a parameterless constructor needs no `New` to have the others. Once a class has a `[BhlCtor]`, BHL
refuses `new Unit` and `{..}` unless there is the one without arguments. A parameter can't have a default (declare
an overload); two constructors differ by their BHL arguments, so `float` and `double` are the same one.

An interface: `[BhlInterface(typeof(IWidget))] interface IWidget : IBase { void Update(); }`, its methods are
called on the object as on the native interface.

## Exec, funcs and hand written coroutines

```csharp
interface Unit
{
  // a first VM.ExecState (after self) gets the call's exec; a func argument as is, released after the call
  static void AddTask(Game.Unit self, VM.ExecState exec, [BhlType(typeof(Action)), BhlCoroutine] VM.FuncPtr fn)
    => self.AddTask(exec.Spawn(fn));
}
```

In the declarations' namespace a type named as a declaration is the declaration: a body qualifies it
(`UnityEngine.Transform`), `nameof(Unit)` there is the BHL name.

A coroutine which isn't a `BhlTask` is declared by its class (in the output's `namespace`), the generator adds
reading the args, `Tick` and `Destruct`:

```csharp
[BhlCoroutine]                                 // or [BhlCoroutine("LM3.Name")]
partial class VFXCreate
{
  public void Init(string prefab, Component parent = null) { .. }   // the BHL arguments
  public bool Exec(out VFX vfx) { .. }        // true: still running; the result is the out parameters of the last call
                                              // (several: a tuple), none: bool Exec()
  public void Cleanup() { .. }
}
```

Without `exec` the class is called from C# as is, no VM:

```csharp
var c = new VFXCreate();
c.Init("fx/boom");
VFX vfx;
while(c.Exec(out vfx))
  yield return null;
c.Cleanup();
```

When the body needs the VM (`exec.vm`, a fail by `exec.status = BHS.FAILURE`), the methods take it:
`Init(VM.ExecState exec, ..)`, `void Exec(VM.ExecState exec)` setting `exec.status = BHS.RUNNING` and pushing the
result by `ReturnValue(exec, ..)` (its type is `[BhlCoroutine(Returns = typeof(T))]`, the signature doesn't tell it),
`Cleanup(VM.ExecState exec)`; each one either way.

A new one is better a `BhlTask` function (`[BhlBind]`, see [bhltask.md](bhltask.md)), the class is for what
can't be done so.

## Types

| C# | BHL |
|---|---|
| `int`, `uint`, `long`, `short`, `byte` … / `float`, `double` / `string` / `bool` | `int` / `float` / `string` / `bool` |
| `Val` | `any` |
| `IList<T>` (a field also `List<T>`, a return also `RefcList<T>`) / `IList` | `[]T` / `[]any` |
| `Action<..>`, `Func<..>`; `[BhlCoroutine]` on the parameter | `func(..)`, `coro func(..)` |
| `[BhlType(typeof(Action<..>))] VM.FuncPtr` | the same, the func itself (a coroutine's, `exec.Spawn`) |
| `(int, string)` returned | several values |
| an enum, a class | by name: `[BhlClass]`, or `[BhlType("Name")]` for one declared elsewhere under another name |
| `bhl.IType` | `Type` |

A type that isn't a `[BhlClass]` (bound elsewhere, e.g. by meta) must be declared in the `sources`, else it's an
error: an enum of a generated source not generated yet would otherwise be bound as a class.

Native types of one short name in different namespaces may both be bound; where such a type is used it's qualified
(`Game.New.RewardWindow`), its short name alone is an error.

One native type may be named by classes of different configs (the project's `Vector3`, a package's `M2Vector3`): a config
uses its own name, else the one of the config it includes; `[BhlType("M2Vector3")]` picks the other one for a parameter
or a return. Within one config a native type has one name.

## Attributes

A `[BhlAttr]` struct declares an attribute scripts put on their own declarations, `@name(args)`, and is what
the host reads it back into (needs bhl `3.0.0-beta47`):

```csharp
[BhlAttr] public struct export {}                       // @export
[BhlAttr("ui.range")] public struct Range               // @ui.range(0, 100, Kind.Soft)
{
  public float min, max;
  public Kind kind;
}
```

```csharp
if(field_symbol.TryGetAttr(out Range r))                // generated, an overload per struct
  slider.Setup(r.min, r.max);
```

It's named as the struct, or by the name given; without one it's in the BHL namespace of its C# one, as a class
is (`decls_namespace`). The public or internal fields in the order written are the arguments: a `bool`, a number,
a `string` or an enum bound to BHL - constants are all BHL takes there, so any other type is an error. All of them
are to be given by a script, there are no defaults. Constants, static fields, properties and methods of the struct
aren't arguments.

## Regenerating

| | |
|---|---|
| `Generate Bindings` (Control Panel) | now; says so when the bindings are up to date |
| `BindGen` (`AssetPostprocessor`) | a `.cs` of the bindings changed - but only what Unity imports, and only once Unity has focus |
| `Auto` tickbox (Control Panel) | a watched file changed, focused or not; off by default, per developer |
| `Tools~/bindgen <config.json>` | from a console, an IDE file watcher or a build step; needs the .NET runtime |

`Auto` watches the configs (the one next to `bhl.proj` and the ones it `includes`) and the files the outputs
name in their `//dep:` headers - that is, what Unity itself can't see: `bhl_bindgen.json` usually lives
outside the Unity project, and so may the sources. A declarations file added since the last generation isn't
watched yet; inside the project the postprocessor catches it, outside it the next regeneration does.

The poll is a background thread, the generation is on the main thread. A save burst is one regeneration
(0.5 s quiet window); a change which doesn't affect the bindings writes nothing and costs no reload. It's off
during Play Mode, where regenerating would reload the domain.

### One at a time

A generation holds an advisory lock on its config (`BindGenLock`: a temp file, `FileShare.None`), so the
editor and the console tool can't write the same `result_dir`s at once - a run sweeps the generated files
which aren't in its own set, and two overlapping runs with different sets delete each other's output. The
editor doesn't wait (the other run makes the same files) and says so when the button was pressed; the tool
waits 30 s and then fails with a non-zero exit.

## The parser

C# is read by a hand written parser of declarations only (`Editor/BindGen/HandParser.cs`), nothing is compiled:
that's what lets the editor run the generator in-process, without the .NET SDK.

`Tools~/bindgen.Tests` checks it against Roslyn: both parse the fixtures and any difference of the models is a
failure (`BothParser` names the file and the differing line of the dump). Roslyn is a dependency of those tests
alone — the prebuilt tool in the package zip carries the hand parser only, 116 KB instead of 9 MB of
`Microsoft.CodeAnalysis`. The release workflow runs the tests before building the tool.

```sh
dotnet test "Tools~/bindgen.Tests"
```

Fixtures: `Fixtures/` is a working config the real `Generator` runs over, so everything there must be
generatable; `Syntax/` goes straight to the parsers, so it may hold what the generator rejects (arrays, tuples,
nullables) and the corners nobody writes by accident. A construct the hand parser rejects outright kills the
whole file's model, which would leave the check comparing two identical error strings — `SyntaxFixtureParsesIntoAModel`
guards against that.
