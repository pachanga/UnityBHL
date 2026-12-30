# Changelog

All notable changes to this package are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.79.0] - 2026-12-30

### Changed
- Needs BHL `3.0.0-beta69`: the scripts and the baked bundle must be recompiled, writing to a field of a copy of
  a struct (`obj.pos.x = 1`) is a compile error. See the BHL changelog for the versions since `3.0.0-beta63`

### Fixed
- Hot reload of a module with a changed class: the module itself used the old class, and so did its importers unless
  reloaded after it. An importer is now reloaded as well and goes after its imports
- Recompile with `hotReloadOnRecompile` reloads every loaded module, `BHL.ReloadAllModules`. A change in a module
  imported by a script but having no `ScriptBHL` of its own was missed
- A fiber of a coroutine `Update` which threw on its first tick is released, its defers are run

## [0.78.0] - 2026-12-30

### Changed
- bindgen: a function, a method or a constructor of the output compiled with `BHL_FRONT` throws `NotImplementedException`
  with its name when it's called, its callback was `null`: a host without Unity can register the declarations of
  the bindings which need Unity. The output compiled without `BHL_FRONT` is the same

## [0.77.2] - 2026-12-29

### Changed
- bindgen: a native list or map type (`List_<T>`, `Map_string_<T>`) defined by a config from `includes` isn't defined
  again, the output uses the one of that config (the `t_..` fields are public for it). It was defined by every config
  using it, and with `BHL_FRONT` after the output with native types that threw. Regenerate the bindings

## [0.77.1] - 2026-12-23

### Changed
- Needs BHL `3.0.0-beta63`: `At(idx)` on every array, the reference rules of `ValList` and `ValMap` written down
  (BHL `docs/csharp-bindings.md`, "Reference counting"). The generated code is the same

## [0.77.0] - 2026-12-23

### Changed
- Needs BHL `3.0.0-beta62`, where a field getter gives a value the caller owns. The generated getters follow it:
  a pooled list (`RefcList<T>`) or a refcounted dictionary kept by a field is retained when a script reads the field

### Fixed
- Reading a field of a pooled struct type (one kept in a `ValHolder<T>`) no longer leaves its holder out of the pool
  (fixed by BHL `3.0.0-beta62`, the generated code is the same)
- A getter of a field of `Val` (BHL `any`) gave the `Val` boxed as an object, it gives the value itself

## [0.76.0] - 2026-12-23

### Added
- A dictionary can be returned and be a field: `IDictionary<string, T>` of a builtin `T` (a field may be a
  `Dictionary<string, T>`) is BHL's `[string]T` behind a native map type (`Map_string_<T>`). A returned one or a field
  read is the C# dictionary itself, a field assigned gets a new dictionary. Needs BHL `3.0.0-beta61`

### Changed
- A dictionary parameter gets a C# dictionary as it is; a script's map still comes as a copy

## [0.75.0] - 2026-12-23

### Fixed
- A function read from a list of functions (`IList<Action<...>>`) has a reference of its own: the generated
  conversion retains it. Needs BHL `3.0.0-beta60`, where the conversion of a native list type owns its result

## [0.74.0] - 2026-12-23

### Changed
- Needs BHL `3.0.0-beta59`, which changes how lists cross the boundary (README, "Types"):
  - a native function can write to its `IList<T>` parameter when a script passed a BHL array: `Add`, `Insert` and
    the indexer's set of the view used to throw `NotImplementedException`
  - assigning an array to a list field of a `[BhlClass]` gives the field a new list instead of updating the one it had
    in place: a script which read the field before no longer sees that list change
  - a refcounted item read from a list of `any` no longer loses a reference of the list's

## [0.73.0] - 2026-12-19

### Added
- A warning in the console when the bytecode was compiled against other native bindings than the registered ones
  (the natives fingerprint of BHL v3.0.0-beta58, which the package now needs): native calls of such
  scripts may land on other functions.

### Removed
- The package no longer uses the named bindings of BHL (`BindingsRegistry`, the required bindings of a compiled
  file), which BHL drops in v3.0.0-beta57: `BHL.SetBytecode` only attaches the bytecode, the default VM
  (`DefaultVMCreator`) has the package's own bindings and nothing found by reflection. A project with bindings of
  its own passes them with its `IVMCreator`.
- `TypeVector3` and the `Vector3` fields of a script class in the inspector of `ScriptBHL` (`FieldType.Vector3`,
  `FieldValue.Vector3Value`, `FieldValue.Vector3ToVal`): the package has no type of Unity of its own.

## [0.72.0] - 2026-12-19

### Changed
- The package's own bindings (`:unitybhl`) are no longer a named `bindings` entry: `UnityBindings` is a static class
  with `RegisterBegin` / `RegisterEnd`, in the shape of the generated ones, and `bhl.proj` lists
  `./Runtime/Bindings/*.cs` as `bindings_sources`. A generated `entry.cs` calls it first; a hand-written entry has to
  (`new UnityBindings()` and its discovery by `[BhlBinding]` are gone). A project with a generated entry includes the
  package's `bhl.proj`, a non-Unity one too: `UnityBindings.cs` is now a part of `UnityBHL.csproj`.
- `VMCreator` without bindings registers `UnityBindings` itself.

## [0.71.1] - 2026-12-18

### Fixed
- `entry.cs` was deleted by a Unity editor which still had the generator of 0.70.0 loaded, as a stale file of its
  own: the project didn't compile without the entry, so the new generator was never loaded. The file has a header of
  its own now, which an older generator leaves alone. Generate it outside of the editor first (the `bhl_bindgen` task)

## [0.71.0] - 2026-12-18

### Added
- `entry_class` of `bhl_bindgen.json`: bindgen writes `entry.cs` with an `IUserBindings` class of that name for the
  config it is run on, its `Register(types)` calls `RegisterBegin` then `RegisterEnd` of every config it includes and
  of the config itself, so the hand written `register.cs` of a project isn't needed (delete it: two entries among the
  bindings sources is an error of the BHL compiler). Only the root config's field counts
- The order is the included configs first. A project which registered its own bindings before a package's may get
  `class 'X' doesn't implement interface 'I' method ..`: the check was skipped before, the interface of the package
  had no methods yet when the class was set up. Declare the method on the class

## [0.70.0] - 2026-12-17

### Added
- `@startup`: a function a script tags with it is called by the game once it has started. The package's bindings
  declare the attribute, in the global namespace, so it needs no import: the project includes the package's
  `bhl.proj` in its own and calls `vm.TryExecuteStartupFuncs(args, on_error)` when it is ready. A function which
  can't take the arguments is not called and reported. A project which declared `startup` itself drops that
  declaration
- `vm.TryFindFuncsWithAttr(attr_name, funcs)` and `vm.TryExecuteFuncsWithAttr(attr_name, args, on_error)`
  (`Runtime/VMAttrs.cs`): the same for any attribute, the functions are found by bhl's index of attributes, only
  the modules having them are loaded. False when the scripts are compiled by bhl older than `3.0.0-beta55`
- `ScriptBHL.TryGetHost(vm, instance, out host)`: the `ScriptBHL` a script component is attached to, by its `host`
  field. This is how bindings get from a component a script passes them to its `GameObject`
- `FieldValue.Vector3ToVal` and the tag `TypeVector3`: the bindings having a type for `Vector3` set them, a script
  field of that type is then set from the inspector

### Changed
- **Breaking:** needs bhl `3.0.0-beta56`
- **Breaking:** the module of the package's own bindings is `:unitybhl` and its namespace `unitybhl`, they were
  `:unity` and `unity`; the bindings are named `unitybhl` too (`bhl.proj`, `[BhlBinding]`). `:unity` is left to the
  packages of Unity bindings
- **Breaking:** the base class of a script component is `unitybhl.Component`, it was `unity.BHLComponent`. It has
  `Awake`, `Update`, `OnDestroy` and the field `host` (`any`), the fields `gameObject` and `transform` are gone
  and `ScriptBHL` no longer sets fields named so. The script the editor creates is written this way

### Removed
- **Breaking:** `Vector3`, `Quaternion`, `Transform`, `Rigidbody`, `GameObject` and `Log`, `LogWarning`, `LogError`
  of the module, with their C# side (`TypeQuaternion`, `TypeTransform`, `TypeRigidbody`, `TypeGameObject`,
  `UnityBindings.New*`, `NativeStructCodec`). The package attaches scripts to the engine and declares no types of
  Unity: those come from the bindings of the project or of a package of Unity bindings, each type declared in one
  place with all its members. A `Vector3` value set in the inspector is kept in the scene and not applied, with a
  warning, until `FieldValue.Vector3ToVal` is set

## [0.69.0] - 2026-12-16

### Changed
- **Breaking:** needs bhl `3.0.0-beta54`, where the name of a native module starts with a colon. The module of the
  package's own bindings is `:unity` and its namespace `unity` again: `import ":unity"`, `unity.BHLComponent`,
  `unity.Vector3`. It was `unity:core` / `unity.core` in 0.68.0 and `unity` before it, so a script written for 0.67.0
  changes its import only
- `module` of `bhl_bindgen.json` is named the same way, a colon, a vendor and the module: `":bitgames:reflect"`. bhl
  refuses to register a module named without the colon

### Fixed
- A `ScriptBHL` project's native module registered after the VM was made (bindings resolved from the bytecode) didn't
  reach the VM since 0.68.0: it was looked up by the name of the bindings (`unity`), which the module (`unity:core`)
  no longer had. The module of bindings `unity` is `:unity`

## [0.68.0] - 2026-12-15

### Changed
- **Breaking:** the module of the package's own bindings is `unity:core` and its namespace `unity.core`, it was
  `unity`: `import "unity:core"`, `unity.core.BHLComponent`, `unity.core.Vector3`. A script with `using unity.core`
  names them as before without the prefix. The script the editor creates (`Assets > Create > BHL > Component`) is written this way
- `module` of `bhl_bindgen.json`: the name to give it is a provider and a module with a colon between
  (`dotnet:reflect`, as `std:io` and `unity:core`), 0.67.0 said `bind:reflect`

## [0.67.0] - 2026-12-15

### Changed
- Needs bhl `3.0.0-beta53`: its `std.bind` is `std.symbols`, which `BHLComponent` is declared with, and its
  native modules are named with a colon (`import "std:io"`)
- `module` of `bhl_bindgen.json` is to be named the same way, with a prefix and a colon: `"module" : "bind:reflect"`,
  `import "bind:reflect"`. The colon tells a native module from a script file in an import. Nothing checks it

## [0.66.0] - 2026-12-14

### Added
- `module` of `bhl_bindgen.json`: the bindings of the config are defined in a native module of that name instead
  of the global one, so a script sees them only after `import "<module>"`, the way it gets BHL's own `std`:

  ```json
  { "namespace" : "Game.Reflect", "register_class" : "Reflect_Bindings", "module" : "reflect", .. }
  ```

  `RegisterBegin(..)` registers the module, nothing else changes for the project calling it. Bindings of other
  configs keep naming the module's classes (a global function may take a `reflect.Type`): BHL looks a type up in
  the registered modules too. A namespace is still what the names say (`"reflect.Type"`), the module doesn't add
  one. A config without `module` generates exactly as before

## [0.65.0] - 2026-12-11

### Added
- `[BhlCtor]` on a method of a `[BhlClass]` interface binds a constructor with arguments, bhl
  `3.0.0-beta51`'s `new Unit("orc", 7)`. Without a body it is the native constructor of those
  arguments, with one the object is made by the body - for a factory, a copy, a pool:

  ```csharp
  [BhlCtor] void New(string name, int hp);
  [BhlCtor] static Game.Unit Clone(Game.Unit other) => other.Copy();
  ```

  The method's name means nothing and there may be several, told apart by their BHL arguments.
  bhl runs a class's creator and then the constructor picked, so with a `[BhlCtor]` the creator only
  makes the slot and the constructor makes the object: nothing is constructed twice, and a native
  type without a parameterless constructor can be created from BHL at all, which it couldn't be.
  `New = true` becomes the constructor without arguments, so `new Unit` and `{..}` keep working
  beside the others

  A parameter can't have a default - bhl's `DefineCtor` has nowhere to say how many are optional -
  and an overload says the same. A class without a `[BhlCtor]` is generated exactly as before

### Changed
- the package now asks for bhl `3.0.0-beta51`, which is where constructors are. It comes with bhl's
  own breaks since beta44: compiled files are of a new format (beta48, beta49), so everything
  compiled before must be recompiled and an older runtime can't read the new files; and a script
  method named like its class is a constructor now, or an error if it returns a value

### Fixed
- 0.64.0 asked for bhl `3.0.0-beta45`, which isn't a released version: bhl's releases around it
  are beta44 and beta47, and attributes are in beta47

## [0.64.0] - 2026-12-10

### Added
- `[BhlAttr]` on a struct declares a BHL attribute, bhl `3.0.0-beta47`'s `@name(args)` on a script's
  class, function, field and so on. It's named as the struct or after the name given, and its fields
  in the order written are the arguments:

  ```csharp
  [BhlAttr] public struct export {}
  [BhlAttr("ui.range")] public struct Range { public float min, max; }
  ```

  The same struct is what the host gets it back in - bindgen generates a `TryGetAttr` overload per
  struct, so nobody compares names or indexes `Const[]` by hand:

  ```csharp
  if(symbol.TryGetAttr(out Range r)) ..
  ```

  An argument is a `bool`, a number, a `string` or an enum, which is all BHL takes there - constants.
  A field of any other type is an error at generation, as it would declare an attribute no script
  could write; so is a field the generated reader couldn't assign, a private or a readonly one

### Changed
- the package now asks for bhl `3.0.0-beta45` (which isn't a released version, attributes are in
  beta47 - corrected in 0.65.0). Nothing of the package itself uses them: bindings without a
  `[BhlAttr]` generate as before and still compile against beta43

### Fixed
- a new file with nothing but `[BhlEnum]` in it didn't make the editor regenerate the bindings until
  some other file of theirs changed: the editor's list of what makes a file a declarations one
  missed the attribute (the generator's own had it)

## [0.63.0] - 2026-12-09

### Added
- `[BhlEnum]` resolves a plain `typeof` by the declaration file's `using` directives when the short
  name is ambiguous - the same thing the C# compiler does with that very `typeof`, rather than
  making the author spell out a namespace their own file already imports
- a member named in an attribute - `nameof(T.Member)`, a `[BhlBind]` method, a `[BhlNative]` field -
  is refused when the sources have that member on two types of the same short name. Members are
  looked up by the short name of their type, so one would quietly take the other's place.
  Only the member which really is on both is refused: two same-named types whose members differ are
  fine and common - a game and its m3 package each have a `Script`, and those keep working

## [0.62.0] - 2026-12-09

### Changed
- `[BhlEnum]` finds its enum by the name written in the `typeof`, and says so when that name is
  ambiguous instead of picking one. Two enums of the same short name in different namespaces is
  ordinary in a Unity project - drm's sources have 151 such names, `Axis`, `State`, `Condition`
  among them - and since the values go into the generated output, the wrong enum would mean the
  wrong numbers. Qualifying the `typeof` with enough of its namespace settles which was meant

## [0.61.0] - 2026-12-09

### Added
- `[BhlEnum(typeof(T))]` binds a native enum as a BHL one, named after it or after the name given.
  It goes on any declarations type as a carrier, as many times as needed - the carrier's own name
  means nothing:

  ```csharp
  [BhlEnum(typeof(EnumHapticFeedback))]
  [BhlEnum("Platform", typeof(EnumPlatform))]
  interface Enums {}
  ```

  The values are read from the enum in the sources, named and numbered as C# has them - implicit
  increment, explicit values, hex and the bit operators - so there is no second list to keep in
  step. Both parsers hand the members to one resolver rather than working the numbers out
  separately, which is the only way they could come to disagree.

  They are written out as numbers rather than as `EnumX.Member`, because bhl's `.cs` reader parses
  the registration with `BHL_FRONT` defined without compiling it and couldn't resolve a member.
  The generated `CheckEnumValue` checks each name and number against the native enum at startup,
  outside a release build, which is what catches a value this worked out wrongly

  Until now bindgen knew enums only well enough to marshal them as arguments; registering one was
  the single thing `metagen_bhl_bind` could do and it could not

## [0.60.0] - 2026-12-09

### Added
- `ToVal()` and `FromVal(out T)` as extensions on every bound type, in a generated `BhlValConv`:
  `spawn.ToVal()`, `v.FromVal(out M3SourceSpawn spawn)`. They are found from the value rather than
  from a type name nobody remembers - which matters because the wrong way,
  `Val.NewObj(value, Types_X.Value)`, stays valid C# and only fails once an accessor reads the Val,
  far from whoever built it. `FromVal` takes an `out` rather than returning: a `Val` says nothing
  about which type to read it as, so the overload is picked by the variable's type, at compile time

### Changed
- `ToVal(this T)` used to be generated only for the types with a generated codec, so the encodings
  which most needed it - `Pooled` above all - were the ones without. `BhlValConv` has it for every
  bound type now, and the codec keeps only `Encode`/`Decode`, which it and the accessors are built
  on. Existing `value.ToVal()` call sites resolve to the new one unchanged
- `Types_X.ToVal`/`FromVal` stay as the single implementation the extensions call, and as the
  unambiguous spelling: a file importing two binding namespaces which bind the same native type
  has to qualify

## [0.59.0] - 2026-12-09

### Removed
- `[BhlClass]`'s `Pod`, `CustomRW` and `AutoCodec`, deprecated since 0.51.0 in favour of
  `ValueType`. A declaration still using one no longer parses, and the property no longer exists to
  compile against - a loud break rather than a quiet change of meaning. Every binding in drm,
  merge2, mmm and puzzles/m3 was migrated first, and all of them regenerate byte identical without
  the flags
- with them the **raw box** representation: `Pod` was the only thing that produced it, so the
  generator drops from four ways of keeping a value to three - in the Val's numbers, in a pooled
  holder, or as an ordinary object. `Unsafe.Unbox` and the re-box on every write are gone

## [0.58.0] - 2026-12-08

### Added
- BHL Profiler: a **Totals** mode, bhl `3.0.0-beta43`'s `ProfilerTotals` - how much of the time is
  the VM itself against the native calls and coroutines it runs, and nothing per function. It keeps
  one timestamp per event and no table, so it distorts far less than the per function mode, and it
  reports its own measuring cost so the VM's real share can be read as a range. It answers the
  question worth asking first, which the per function table only answers by adding its rows up

### Changed
- the profiler modes are ordered by what they cost to run - Off, Totals, Per function, Unity
  Profiler - and "Collect stats" is now "Per function", which says which of the two tables it is.
  Switching modes resets the baseline the dump is measured over, as attaching always did

## [0.57.0] - 2026-12-08

### Fixed
- a `ValueTypeEncoding.Pooled` class generated a `Types_X` helper which made and read its `Val` as
  a plain object - `Val.NewObj(o, Value)` and `(T)v.obj`. The value of a Pooled one lives in a
  `ValHolder<T>` inside `Val.obj`, so a `Val` built that way threw `InvalidCastException` the
  moment a generated accessor read it through the holder. Hand written C# calling
  `Types_X.ToVal(..)` was the way to hit it - the emitted function bodies had always been right
- a Pooled class had no `native_object_getter`, so anything asking the type for the native object
  behind a `Val` got the holder instead of the value

## [0.56.0] - 2026-12-07

### Added
- BHL VM Stats and BHL Profiler each have a toggle for the scripting define their section needs,
  `BHL_OPCODE_STATS` and `BHL_PROFILER` - the switch sits with the feature instead of in Player
  Settings, where it's easy to leave on. The toggle reads the define (what the next compile sees)
  while the section reads `#if` (what the last one did), so while those disagree it says the
  recompile is pending - and in Play Mode, that Unity defers it until you stop
- the profiler's Unity Profiler samples carry the sample's kind: `bhl:`, `native:` or `coro:` in
  front of the name, so a box in the timeline says whether it's script or the C# behind a binding,
  and typing `native:` in the Profiler's search filters to the bindings. The words are
  `ProfilerStats.Dump()`'s own, so the table and the timeline read alike

### Changed
- `UnityProfiler.Begin` takes bhl's `ProfilerSample` rather than a bool, following
  `IProfiler` in bhl `3.0.0-beta42`, which the package now asks for. Only a project with
  `BHL_PROFILER` on is affected - everything profiling-related is behind the define
- both define toggles are drawn outside the Play Mode check, so they can be switched before
  playing. The opcode counters are static and outlive Play Mode, so a dump after stopping still
  shows the last run

## [0.55.0] - 2026-12-07

### Added
- **BHL Profiler** window (BHL ▸ Profiler): per tracked VM, attach bhl's `ProfilerStats` and read
  self/inclusive time and call counts per script function, native call and coroutine tick - or
  attach `UnityProfiler` and have them sampled into the Unity Profiler timeline instead, next to
  the engine work around them rather than inside one opaque `VM.Tick`. Its own window rather than
  another VM Stats section: VM Stats is a live gauge, this is a measurement you start, play
  through and read
- `UnityProfiler`, a `bhl.IProfiler` forwarding to `UnityEngine.Profiling.Profiler`

### Changed
- the package now asks for bhl `3.0.0-beta41`, which is where the profiler is. 0.55.0 still
  compiles against beta40 as long as `BHL_PROFILER` is off - everything new is behind the define,
  `UnityProfiler.cs` included, because `bhl.IProfiler` doesn't exist in an older bhl at all

## [0.54.0] - 2026-12-07

### Added
- BHL VM Stats, Opcodes: a Dump says what the counts are *per* - `counted over 42.3 s of play
  since Reset, 12.5 K opcodes/sec`. bhl counts opcodes but doesn't time itself, so the denominator
  is unscaled Play Mode time since Reset, which a paused editor doesn't dilute. It is the game's
  whole elapsed time rather than the part spent in the VM, so it says how much work the game asks
  of BHL - not what share of a frame BHL costs, and not how fast the interpreter is. Without a
  Reset there is no start to measure from and it says so rather than inventing one

## [0.53.0] - 2026-12-07

### Added
- `[BhlStored]` on a `[BhlClass]` property says it is the value's storage, so an `Auto` or `Inline`
  value type keeps it in one of the Val's numbers. Without it the layout is guessed, as before, from
  the `{ get; set; }` properties which aren't `[BhlNative]` ones - every declaration written so far
  keeps that guess and nothing generated moves. Marking is for the two cases the guess can't express:
  a stored member bound under another name (`[BhlNative]`, which the guess always skips) only gets
  into the layout by being marked, and marking the rest makes a property computed from them stay out
- `ValueTypeEncoding.Inline`: kept in the Val and nothing else will do. It doesn't guess - the
  layout is the `[BhlStored]` properties and they have to be there - and a layout which doesn't fit
  in the Val is an error rather than `Auto`'s quiet fall back to a pooled holder. Worth asking for
  when a type is small and hot enough that growing past the Val's 4 numbers is a regression

### Fixed
- a `[BhlNative]` renamed property in a generated codec was read and written under its BHL name
  rather than the native one. It couldn't be reached before - the guess skips `[BhlNative]`
  properties, so no layout could hold one - and `[BhlStored]` is what makes it reachable

## [0.52.0] - 2026-12-07

### Changed
- BHL VM Stats reads as a table - `in use`, `idle`, `reused`, `new`, `reuse %` per pool, with what
  the words mean spelled out underneath - instead of `1234(hit)/56(miss)/10(idle)/46(busy)` on one
  line. A figure turns orange when it has come out higher at the end of three 2 s windows in a row:
  a climb rather than the usual rent-and-return sawtooth, which is what a leak or an undersized pool
  looks like, and it needs no threshold tuned per game
- BHL VM Stats: the coroutine row has its reuse columns. `CoroutinePool` does report `HitCount` and
  `MissCount`; only `idle` is genuinely unknown, the free lists being a `Pool<Coroutine>` per
  concrete type and per thread which it counts across without aggregating
- BHL VM Stats: the exec states are a table too, and say **slots reserved** rather than "size" -
  they were always the backing arrays' capacity (`exec.stack.vals.Length`), never how deep anything
  currently is. Only `max` is watched for a climb: it's a high water mark, so it rising means every
  exec state reserves more from then on

### Added
- BHL VM Stats has a **Value holders** section: `ValHolder.Outstanding`, where a
  `ValueTypeEncoding.Pooled` binding keeps its values. Its own section because the pools are per
  held type and per thread rather than per VM, and bhl only exposes the total

## [0.51.0] - 2026-12-07

### Added
- `unity.Vector3` and `unity.Quaternion` are value types (bhl 3.0.0-beta36's
  `ClassSymbolNative.is_value_type`): comparing one with `null`, assigning `null` to one or
  reaching through it with `?.` is a compile error naming the type instead of a check which was
  always false. Set unguarded, so the `.cs` reader sees it too and the LSP and the CLI agree with
  Unity - which needs beta39's reader, that takes a member assignment. `Transform`, `Rigidbody`
  and `GameObject` are references and unchanged
- bindgen: `[BhlClass]` takes `ValueType = ValueTypeEncoding.Auto | Custom | Pooled`, saying that the
  class is a value type and **how** its value is kept in a `Val`. `Auto` **picks the cheapest
  representation which fits** - the Val's own numbers when the layout allows it (codec generated
  from the properties), else a pooled holder beside it - while `Custom` (the numbers, your
  `Val.Encode`/`Val.Decode`) and `Pooled` are taken as written. Neither allocates on a write and
  neither is ever null, so what `Auto` picked isn't observable from a script. One property in place of the
  three independent bools `Pod`/`CustomRW`/`AutoCodec`, whose two illegal combinations had to be
  caught at generation time and where `CustomRW = true, AutoCodec = true` contradicted itself - the
  read/write being generated, not custom. **Fully compatible**: the three legacy flags are still
  read and keep behaving *exactly* as they did - `Pod = true` is still a raw box, nullable, re-boxed
  on every write, and `CustomRW`/`AutoCodec` are unchanged - so upgrading the package changes no
  existing binding. Only an explicit `ValueType` opts into the new behaviour, a declaration at a time.
  The three are `[Obsolete]` now, so each legacy declaration warns with what it maps onto and that
  migrating **changes behaviour** - they are not drop-in equivalents, the new ones are value types
- bindgen backs a `ValueType = ValueTypeEncoding.Pooled` `[BhlClass]` with bhl's pooled
  `ValHolder<T>` rather than a raw box - nothing is boxed, despite what the old `Pod` suggested.
  The legacy `Pod = true` keeps the raw box; migrating the declaration is what takes this up.
  The generated setter wrote `ctx.obj = f` after every field write - a copy on write which always
  copied, so **every** `rect.x = ..` from a script allocated a box (drm's `Rect` and `ConfArc`).
  `ValHolder.MutableRef` writes straight through when nothing else holds the value and copies into
  a pooled holder only when it's shared, so the semantics are the same and 100k unshared field
  writes allocate ~6 KB of fixed JIT noise instead of 2.4 MB. Reads go through `Ref`, a method's
  self through `MutableRef` (so a method which changes self needs no write back), and the value is
  refcounted (`SetObj`, not `SetObjNoRefc`) - `MutableRef` decides by that count.
  `ValHolder<T>` requires a struct, which a `Pooled` declaration always was
- bindgen marks a class declared with `ValueType` never null (`cl.is_value_type = true`), so comparing one with
  `null`, assigning `null` to it or reaching through it with `?.` is a compile error naming the type
  rather than a check which was always false. An `Auto`/`Custom` one has no null to hold at all; a
  `Pooled` one gets a `cl.default_init` saying what its zero is, so a declared and never assigned
  variable holds a pooled holder instead of nothing - reading a field of one used to throw a
  `NullReferenceException`. Needs bhl 3.0.0-beta40's `ClassSymbolNative.default_init`.
  A class bound without `ValueType` is unaffected and still nullable - a legacy `Pod = true` and a
  native C# struct included; that stays the way to say "unset is a state this has". Emitted unguarded, so the `.cs` reader
  sees it and the LSP and the CLI agree with the host
- BHL VM Stats has an **Opcodes** section: `Dump` and `Reset` for bhl 3.0.0-beta38's
  `VM.OpcodeStats`, the dump shown selectable rather than logged since what you do with it is
  copy it. The counting lives in the VM's exec loop, so it's there only with `BHL_OPCODE_STATS`
  in Scripting Define Symbols - the section says so when it's off

### Changed
- Needs `com.bitgames.bhl` 3.0.0-beta40 (was beta27). `BHL.AttachBytecode` calls
  `BindingsRegistry.EnsureRequiredBindings`, which beta32 renamed `RegisterRequiredBindings` to:
  it version checks what the `Types` already carries and consults the registry only for the rest,
  so a host registering its own bindings (`Types.RegisterBindings`) never triggers the domain scan.
  beta34 kept the old name as an `[Obsolete]` forwarder, so this was a warning rather than a break
- `BHL.AttachDebugServer` in a **player** now needs `BHL_DEBUGGER` defined: since beta38 the VM
  only calls into the debugger under `UNITY_EDITOR` or `BHL_DEBUGGER`, and `StartListening` throws
  without one instead of listening for breakpoints that would never fire. The editor is unaffected

## [0.50.0] - 2026-11-26

### Added
- bindgen: a parameter `IDictionary<string, T>` of a builtin `T` is BHL's `[string]T`, a copy of the map
  (`BindConv.ToDict` / `PopDict`); a map isn't returned or a field

## [0.49.2] - 2026-11-24

### Fixed
- `BHLModuleBrowser.AnyFuncPattern` finds a function with a return type (`func float Foo(`, `coro func []string Bar(`):
  the pickers of functions missed it, a field showed it as not found

## [0.49.1] - 2026-11-23

### Fixed
- `BHL.ReloadModules` loads the imports a module needs first (a new module's, a new import of a reloaded one): its
  setup failed with "Module '...' not found" (e.g. a pushed module importing a library module the app hadn't loaded)

## [0.49.0] - 2026-11-23

### Added
- `BHLModuleBrowser` searches any bhl.proj: `LoadProj(path)` (parsed again when the file changes) and the optional
  `proj` of `GetSearchRoots`, `FindModuleFile`, `FindModuleCompletions`, `FindFuncCompletions`, `DrawModuleField`,
  `DrawFuncField` (null - the project's, as before), e.g. the tests of a tool with a bhl.proj of their own
- Up / Down in `DrawModuleField` / `DrawFuncField` move the highlighted completion, Enter takes it (the best one
  unless moved); `DrawCompletions` takes the highlighted row

### Changed
- The completions of modules and functions are fuzzy, best first (`FuzzyScore`, `FuzzyRank`): the chars typed in order
  (`tm3p` - `test_m3_perf`), a start of a word and a run of chars count more; a substring still matches. The module
  lists are cached per bhl.proj

## [0.48.0] - 2026-11-23

### Fixed
- The .NET build (`Runtime/UnityBHL.csproj`, `NO_UNITY`) has `Bindings/BindConv.cs`: bindgen's output uses it
  (`BindConv.NoOrigin`), only `Bindings/UnityBindings.cs` needs Unity
- `Runtime/UnityBHL.csproj` takes the path of bhl's `bhl_runtime.csproj` as `BhlRuntimeProject`: a package
  symlinked into `composer/vendor` (a checkout under development) has its relative default resolved from the
  link's target, so a referencing project passes its own
  (`AdditionalProperties="BhlRuntimeProject=<full path>"`). The property isn't passed on to bhl_runtime: with it
  bhl_runtime was built twice in parallel into one output dir

### Added
- The bindings generator from PHP and a shell, no dependencies: `bin~/bindgen.inc.php` (namespace `UnityBHL`,
  `autoload.files` of `composer.json`) - `bindgen_run`, `bindgen_exec`, `bindgen_dll`, `bindgen_conf_files`,
  `bindgen_source_files`, `bindgen_inputs`...: the package knows its tool and its config format.
  `bin~/bhl-bindgen` (composer's `bin`) runs the tool from a shell, e.g. with `--watch`. A project defining the
  package inline copies `autoload` and `bin` into its definition
- `bindgen --watch`: generates once and then on every change of a file the bindings are made of, so a
  reader of the generated sources - the BHL LSP, which already watches them and reloads - keeps up
  **without Unity**. The watched set is the configs plus the `//dep:` files each output names, so it
  follows the sources rather than the globs, and it's recollected after every regeneration. A save
  burst is one pass (0.5 s quiet window), and a failed generation (a half written file, a broken
  config) is reported without stopping the watch.

  A foreground process on purpose: its lifetime is the on/off switch, so there's no toggle to get out
  of sync with it, unlike the Unity watcher which lives inside a process you can't Ctrl+C. One per
  config - a second refuses and names the pid holding it - and `--exit-on-stdin-close` makes it go
  with an editor which launched it as a task. That's opt-in, since backgrounding gives it a closed
  stdin too, which would have it quit the moment it starts

## [0.47.0] - 2026-11-17

### Changed
- `UnityBindings`' type symbols are reached through a tag type per bound type - `TypeVector3`,
  `TypeGameObject`, `TypeBHLComponent` and so on, each with a `Get(types)` - replacing
  `UnityBindings.Of(types)` and its `Symbols` holder. The symbol stays per `Types`, but it's one
  array load instead of a `ConditionalWeakTable` lookup (~1.8 ns against ~4.8), so there's nothing
  to hoist out of a loop and the `Symbols` overloads of `NewVector3`/`NewGameObject`/… are gone.
  Needs `com.bitgames.bhl` 3.0.0-beta27, which adds `Types.IndexType`/`GetIndexedType`

## [0.46.0] - 2026-11-16

### Changed
- `UnityBindings.cs` is read by bhl's `CsSourceBindings` (the package's `bhl.proj` points its `unity`
  binding at it), so the LSP and the CLI - which never load the Unity assembly - resolve
  `import "unity"` from the registration code itself. What they parse is the declarations with the
  native bodies omitted: everything touching Unity or returning a value is under `#if !BHL_FRONT`,
  the shape bindgen already emits. Needs `com.bitgames.bhl` 3.0.0-beta26, where
  `std.bind.DefineVirtualMethod` takes `params` args - a virtual method without any couldn't be
  declared in the straight-line subset the reader accepts
- `UnityBindings`' type symbols are per `Types` (`UnityBindings.Of(types)`) instead of statics built
  once in a static constructor: the editor's compiles and the Class picker register the module into
  `Types` of their own next to the VM's, and whichever `Register()` ran last used to own the statics,
  so a `Val` could end up carrying a symbol of a different `Types`. The static constructor is gone -
  the reader interprets `Register()` alone and never runs one

### Removed
- `Runtime/Bindings/UnityBindings.bhl`, the hand-maintained signature-only mirror of
  `UnityBindings.cs` which let the LSP/CLI resolve `import "unity"` without loading the Unity
  assembly: nothing imports the module any more, and keeping a second declaration of the same
  bindings in lockstep by hand was its own bug source (see 0.11.1). `UnityBindings.cs` itself stays -
  it registers the module at runtime and the package uses its types (`ScriptBHL`, `FieldValue`,
  `ClassIntrospection`)
- `Runtime/Bindings/bhl.proj`, which existed to make that `.bhl` a source dir; the folder has no
  scripts left. The package's own `bhl.proj` keeps declaring the `unity` binding, now by `name`
  alone: its `sources` glob matched the deleted mirror, and `UnityBindings.cs` can't take its place -
  a `.cs` binding source has to be in the straight-line shape `CsSourceBindings` reads (static
  methods calling the symbols API, no control flow), which a static constructor full of inline
  delegates isn't. The name alone is what `BindingsRegistry` discovers at runtime

## [0.45.1] - 2026-11-13

### Fixed
- `BindGenWatcher.cs` (0.44.0) and `BindGen/BindGenLock.cs` (0.45.0) shipped without their `.meta`:
  every other script of the package has a tracked one, so its GUID is the same in every project,
  and these two would have got a fresh one per install instead

## [0.45.0] - 2026-11-13

### Fixed
- bindgen: one generation at a time per config (`BindGenLock`). The editor (the postprocessor, or the new
  `Auto` watcher) and the console tool write the same `result_dir`s, and a run deletes the generated files
  which aren't in its own set - two runs started around one change hold different sets, so the later one's
  new file was swept away by the earlier one's pass and the project missed a registration with nothing in
  the log to say why. The writes aren't atomic either, so a concurrent reader (the other run, or Unity
  importing after a `Refresh`) could see half a file. The whole run is now under an advisory lock
  (`FileShare.None` on a temp file named by the config's path; the OS drops it if a process dies, so
  nothing goes stale). The editor doesn't wait - whoever holds it generates the same files - and says so
  when `Generate Bindings` was pressed; the console tool waits 30 s and then fails, since a build step
  can't silently skip

## [0.44.0] - 2026-11-13

### Added
- `BindGen`: an `Auto` tickbox next to `Generate Bindings` in the Control Panel (remembered in EditorPrefs,
  off by default) regenerates the bindings when a file they're made of changes, **without waiting for Unity
  to be focused**: edit a declarations file in an IDE and the bindings follow. It closes two gaps of the
  `AssetPostprocessor`, which only sees what Unity imports, and only on focus:
  - `bhl_bindgen.json` itself, which lives next to `bhl.proj` and so is usually outside the Unity project -
    Unity never reports it at all, so changing `sources`, `imports` or `includes` did nothing until the
    button was pressed
  - the sources outside `Assets`/`Packages` (the files the outputs name in their `//dep:` headers)

  The mtime poll is a background thread, as `AutoCompileController`'s; the generation is on the main thread
  (`JsonUtility`, `AssetDatabase.Refresh` and the compile are main-thread-only). A save burst is one
  regeneration (a 0.5 s quiet window), and a change which doesn't affect the bindings writes nothing, so it
  costs no reload. Off in Play Mode: generating would reload the domain and drop the session

## [0.43.0] - 2026-11-12

### Changed
- bindgen: Roslyn is no longer a dependency of the generator, only of its tests. The prebuilt tool in the
  package zip (`Tools~/bindgen/dist`) is **116 KB instead of 9.1 MB** - 99% of it was
  `Microsoft.CodeAnalysis`, downloaded by every project for a parser which was off by default
  (`--parser=hand`) and a check nothing ran. `--parser` is gone, the hand parser is the only one
- bindgen: `Tools~/bindgen.Tests` checks the hand written parser against Roslyn, which used to be
  `--parser=both` with nothing running it: `RoslynParser` and `BothParser` live there now, Roslyn is their
  dependency alone, and the release workflow runs them before building the tool. Fixtures are in two
  kinds - `Fixtures/` is a working config the real `Generator` runs over (so everything there must be
  generatable), `Syntax/` goes straight to the parsers (so it may hold arrays, tuples, nullables and the
  corners the generator rejects). The two parsers agree on every real binding the check was run against
  before the move: 876 funcs and 357 classes over two projects

## [0.42.0] - 2026-11-11

### Changed
- bindgen: the `Origin` of a generated symbol (its C# declaration) is only in the BHL front and the editor
  (`#if BHL_FRONT || UNITY_EDITOR`); a player shares `BindConv.NoOrigin`: no source paths and no objects per symbol

## [0.41.0] - 2026-11-11

### Changed
- bindgen: a generated symbol's `Origin` is its C# declaration (the `[BhlBind]` method, the `[BhlCoroutine]` class,
  the `[BhlClass]`/`[BhlInterface]` declaration and its members): with bhl keeping an explicit `Origin` (3.0.0-beta25+) the LSP's go to definition jumps there rather than to the generated registration

## [0.40.0] - 2026-11-11

### Changed
- bindgen: the result of a `[BhlCoroutine]` class with `bool Exec(out T ..)` is its `out` parameters (several make a
  tuple); `Returns = typeof(T)` is only for `void Exec(VM.ExecState exec)`, next to `out` parameters it's an error:
  drop it

## [0.39.0] - 2026-11-11

### Added
- bindgen: a return (a tuple item, a coroutine's `Returns`) may be a `RefcList<T>`, an array of `T` as `IList<T>`: the
  type tells a C# caller the list is pooled and its reference is the caller's, BHL takes it over when it's returned to
  a script; a `RefcList<T>` parameter or field is an error, BHL passes a list of its own

## [0.38.0] - 2026-11-11

### Added
- bindgen: `Types_<Class>.ToVal(v)`, the `Val` of a native value typed as the class, instead of
  `Val.NewObj(v, Types_<Class>.Value)` written by hand, and `Types_<Class>.FromVal(val)`, the native value of a `Val`
  (encoded and decoded for a `CustomRW` one)

## [0.37.0] - 2026-11-11

### Added
- bindgen: `[BhlClass(.., CustomRW = true, AutoCodec = true)]` generates the codec of a value type kept in the `Val`
  (`Encode`, `Decode`, `ToVal` in `<register_class>_Codecs`): its layout is the declaration's `{ get; set; }`
  properties, bool, numbers and enums (`long`/`ulong` as bits), at most 4; when the native type is in the sources
  each of its non-private instance fields must be in the layout

### Fixed
- bindgen: a declaration interface named as its native type no longer hides the native type's members

## [0.36.0] - 2026-11-11

### Added
- bindgen: one native type may be named by classes of different configs (as meta allowed), e.g. `Vector3` by the
  project and `M2Vector3` by a package it includes: a config uses its own name, else the included one's;
  `[BhlType("Name")]` picks the other one for a parameter or a return. Within one config it's still an error

## [0.35.0] - 2026-11-10

### Changed
- bindgen: the generated part of a `[BhlCoroutine]` class reads the args into locals of its `Init` when none of them is
  disposable (a func, a refcounted list); the `Args` field is kept only for the disposable ones, released when it ends

## [0.34.0] - 2026-11-10

### Added
- Control Panel, Settings: `bhl_bindgen.json` next to `bhl.proj` is shown as `bhl.proj` is, editable in place and validated
  as the generator loads it, with the binding sources, the included configs and the result dirs

## [0.33.0] - 2026-11-10

### Added
- bindgen: `[BhlDefault("expr")]` on a parameter, the BHL default of an argument which can't be a C# default (not a
  compile-time constant, e.g. `M3Pos.None`): the C# parameter has none, the expression is its value when BHL leaves it out

## [0.32.0] - 2026-11-10

### Fixed
- bindgen: native types of one short name in different namespaces (`Game.RewardWindow`, `Game.New.RewardWindow`)
  may be bound both, a use of such a type is qualified; before it was an error

## [0.31.0] - 2026-11-10

### Changed
- bindgen: a type which is neither a `[BhlClass]` nor declared in the `sources` (a class bound by meta must be) is an
  error rather than bound as a class: e.g. an enum of a generated source not generated yet

## [0.30.0] - 2026-11-10

### Added
- bindgen: a `[BhlCoroutine]` class may do without `exec`: `Init(..)`, `bool Exec()` (true while running) or
  `bool Exec(out T result)` with `Returns`, `Cleanup()`, so C# calls it as is, no VM; the `exec` forms stay
- `BhlTaskRun` is a step of a Unity coroutine: `yield return run` ticks it once a frame and disposes it when the
  function is over; `BhlTaskRun.Start(state, static s => ..)` overloads take a state instead of a closure
- `BhlFlow.Run` allocates nothing once the pools are warm: no run object (the run is a struct of the method), and
  `Run(state, static s => ..)` overloads take a state instead of a closure
- bindgen: a static method with a body in a `[BhlClass]` declaration is bound as a method of the class (taking the native
  type first, `self`) or a static one; a class needs no `Script.<Class>_<Method>` and `nameof(..)` of it any more
  (still supported). Its private methods and constants are for the bodies, they're not bound
- the release zip `unitybhl.zip` of a version tag (`.github/workflows/release.yml`), the package with the bindings
  generator prebuilt in `Tools~/bindgen/dist` (`Tools~/bindgen/dist.sh`, not in git): a project's composer taking it
  as the package's dist needs only the .NET 8 runtime for taskman_bhl to run the generator
- bindgen: a first `VM.ExecState` parameter gets the call's `exec` (as a first `VM` gets `exec.vm`);
  `[BhlType(typeof(Action<..>))]` on a `VM.FuncPtr` parameter binds a func argument as is (a direct function, a
  `[BhlClass]` method, the `Init` of a `[BhlCoroutine]` class): with both, a hand written class method is an
  ordinary `Script.<Class>_<Method>(self, exec, ..)`
- bindgen: `[BhlCoroutine]` on a hand written partial class `<Name>` declares the coroutine by the class itself:
  the arguments are the parameters of its `Init(VM.ExecState exec, ..)`, a result is `Returns = typeof(T)`, another
  name `[BhlCoroutine("Name")]`; no separate declaration
- `Documentation~/bindings.md`: a cheat sheet of the bindings generator; `Documentation~/bhltask.md` translated to English
- bindgen: `[BhlBind]` on a static method found in the sources binds it, `[BhlBind("Name")]` under another
  BHL name; the attribute moved to the runtime assembly (conditional on `UNITY_EDITOR`, no attribute data
  in a player) so it can be put on runtime code. The declarations file form `[BhlBind(typeof(T), ..)]` stays,
  a function bound by both or twice is an error naming both places
- bindgen: a first `VM` parameter of a bound method gets the VM running the call (`exec.vm`), it's not a BHL
  argument, after `self` of a class method - as `@bhl_pass_vm` of metagen_bhl_bind
- bindgen: a `[BhlClass]` names its native type in BHL (another class naming it otherwise is an error), `bhl.IType`
  is BHL's `Type`; `[BhlType("Name")]` names a type declared elsewhere under another name
- bindgen: static methods of a `[BhlClass]` (`FuncAttrib.Static`, as `@bhl_static` of metagen_bhl_bind): a `[BhlStatic]`
  method of the interface, called on the native type (an interface can't declare it static in C# 9), or
  `nameof(T.Method)` of a static method of a type of the sources
- bindgen: operator overloads of a `[BhlClass]`: a `[BhlOp("==")]` method of the interface is a static method bound
  under its name and as the operator (as `@bhl_bin_op` of metagen_bhl_bind), both call the C# operator of its two
  arguments; an operator BHL doesn't overload, other than two arguments or no return value is an error
- bindgen: array fields of a `[BhlClass]`, `IList<T>` or `List<T>`: read as the live native list, written by copying
  the BHL array into it (created if null), as metagen_bhl_bind does; the `List_<T>` native list types are defined
  for them too
- bindgen: interfaces, `[BhlInterface("Name", typeof(T), Inherits = new[] { .. })]` on an interface whose methods are
  called on the object as the native interface (`InterfaceSymbolNative`, set up in `RegisterEnd`); a class implements
  interfaces by `[BhlClass(.., Implements = new[] { .. })]`, declared by bindgen or elsewhere (by BHL name)
- bindgen: value type classes, as POD and `@bhl_custom_rw` of metagen_bhl_bind: `[BhlClass(.., Pod = true)]` is kept
  boxed in the BHL value, `CustomRW = true` in the value itself by the project's `Val.Encode(T)`/`Decode(ref T)` (its
  args and returns too, without `custom_rw` in the config); a field set or a method call writes the changed copy back
- bindgen: `[BhlClass(typeof(T), ..)]` and `[BhlInterface(typeof(T))]` without the name: the BHL name is the declaring
  interface's, which in a namespace of its own may be named as the native type
- bindgen: `decls_namespace` of `bhl_bindgen.json`: a declaration in a C# namespace under it is in the BHL namespace of
  the rest, the classes, interfaces and the functions of `[BhlBind(typeof(T), ..)]` interfaces; a base
  of a declaration is the one C# finds when several are named alike
- bindgen: namespaces: a BHL name of a function, a class or an interface may be in one, `LM3.Chip`, defined by
  `types.ns.Nest(..)` as metagen_bhl_bind does, a C# identifier made of it has `_` for `.` (`Types_LM3_Chip`)
- bindgen: `includes` of `bhl_bindgen.json`, the configs of other bindings (e.g. of a package): one run generates each
  to its own `result_dir` and `register_class`, their declarations are known to the including config; an output imports
  the namespaces of the included ones. A cycle, a missing config, a shared `result_dir` or a type named otherwise by
  another config is an error
- bindgen: a `sources` glob starting with `!` excludes its files, e.g. the generated code under a source dir
- bindgen: no `decls` in `bhl_bindgen.json`: the declarations files are found in the `sources`, the files with
  `[BhlClass]`, `[BhlInterface]`, `[BhlBind(typeof(T), ..)]` on a type or `[BhlCoroutine]` on a class
- bindgen: `[BhlType("Name")]` on a parameter, a return value (`[return: BhlType("IList")]`) or a `[BhlClass]` property: the BHL class `Name`
  rather than the C# type's own BHL type, e.g. a C# `IList` as a bound class of `System.Collections.IList` not `[]any`
- bindgen: the C# bases of a declaration which are declarations too: of a `[BhlClass]` the parent class and the
  implemented interfaces, of a `[BhlInterface]` the inherited ones (`interface UIPlate : UIChip`); `Parent`,
  `Implements` and `Inherits` name the types declared elsewhere (e.g. by meta), a base which isn't a declaration
  is an error

### Changed
- `[BhlClass]`, `[BhlNative]` and `[BhlCoroutine]` moved to the runtime assembly next to `[BhlBind]`
  (`Runtime/BhlBindAttribute.cs`, conditional on `UNITY_EDITOR`): a declarations file may be runtime code,
  so its `nameof(Script.<Class>_<Method>)` sees the internal `Script` and is checked by the compiler

### Removed
- bindgen: `[BhlCustom]` and its hand written `Script_<Name>` classes: a coroutine is a `BhlTask` function or a
  `[BhlCoroutine]` class, a function or a class method needing `exec` or a func argument takes `VM.ExecState` and
  `[BhlType(typeof(..))] VM.FuncPtr`; the generated part of a coroutine has no public `Args` / `ReadArgs` any more

## [0.29.0] - 2026-11-09

### Added
- `BhlTaskRun`: starts a `BhlTask` function from C# which has a loop of its own (UI, tools, tests),
  without a BHL call - the same scope and the same per tick semantics a `BhlTaskCoroutine` has, driven
  by `Tick()` instead of the VM, so one flow can be written once and called both from BHL and from C#

  ```csharp
  _run = BhlTaskRun.Start(() => Flows.ClaimReward(id));   // BhlTaskRun<T>.Start for a result
  void Update()    { if(_run != null && !_run.Tick()) { _run.Dispose(); _run = null; } }
  void OnDestroy() { _run?.Dispose(); }
  ```

  `Dispose()` cancels what's left, as the VM dropping a call does, and must be called: unlike a BHL
  call nothing owns this one. It's idempotent and safe after the run is over; there's no finalizer on
  purpose (the pools are per thread, a finalizer runs on the thread of the GC). A `BhlFinallyTask`
  function fits too, by its conversion to `BhlTask`. A run allocates 64 bytes (the `BhlTaskRun` object
  itself, deliberately not pooled: it's held by the caller across frames, where a recycled one handed
  out twice would let a stale reference drive another run), everything else stays at 0
- `BhlFlow.Run(..)` (only with UniTask, `BHL_UNITASK`): awaits such a flow from a UniTask method -
  it ticks the `BhlTaskRun` once per frame instead of the VM

  ```csharp
  bool claimed = await BhlFlow.Run(() => Flows.ClaimReward(id), this.GetCancellationTokenOnDestroy());
  ```

  The token is what the VM's cancellation is for a BHL call: when it fires the run is disposed, so the
  `BhlFinallyTask` functions unwind and the pooled objects come back. `PlayerLoopTiming` is a parameter,
  to tick the flow where the VM ticks its own calls. A function is passed, not a task: a `BhlTask`
  function has to be called with a scope current, so `await Flows.ClaimReward(id)` on its own throws
  before there's anything to await - write the flow as a `UniTask` and bind it with `ToBhlTask()`
  instead if C# is its main caller

## [0.28.0] - 2026-11-09

### Changed
- The `.bhl` change pollers (`AutoCompileController`, and `BHLAssetPostprocessor` in Play Mode) walk the sources with bhl's
  `ProjectConf.CollectSourceFiles`: the `!` excluded dirs of `src_dirs` (bhl v3.0.0-beta16+) are no longer rescanned every
  300 ms, e.g. a dir of level files beside the scripts. Needs `com.bitgames.bhl` 3.0.0-beta23 (beta15-22 don't compile in Unity)

## [0.27.0] - 2026-11-07

### Changed
- BhlTask: a call costs less to start and to end, which is what a short call mostly pays (a tick of a
  parked function was already about 7 ns over a pooled `Coroutine`, a call about 14 ns without an await
  and 31 ns with one). On .NET 10/arm64: a call without an await 37 -> 28 ns, with one yield 56 -> 50 ns
  - `Cancel()` and `Release()` took `remoteLock` once each (about 4.5 ns per uncontended acquire) to
    race with a foreign task (`ToBhlTask`) completing on another thread. A scope which never hosted a
    foreign source was never handed to another thread, so it now takes no locks at all; one which did
    keeps taking them for the rest of its life (it's pooled, and a late `PostRemote` may still come for
    an old version of it)
  - a call which ran to its end skips the cancellation walk: the scope counts the tracked objects which
    haven't pooled themselves yet instead of looking at the stale entries. Foreign sources never
    decrement that count, so they always take the full path
  - a tick of a call without a foreign source doesn't read `hasRemote` (volatile) any more, and
    `BhlTask.Yield()` takes the scope once instead of the awaiter reading the thread static again when
    it suspends and when it resumes. Both measure ~0.2 ns on .NET, they're for IL2CPP where a thread
    static and a volatile read cost more

### Fixed
- The .NET build (`Runtime/UnityBHL.csproj`, `NO_UNITY`) compiles again: `BHLFieldAttributes.cs` is excluded,
  `Task/` builds out of Unity (`BhlTaskScope` logs to `Console.Error`, `BhlTask.WaitSeconds` stays Unity-only:
  no game clock there)

## [0.26.0] - 2026-11-06

### Changed
- Control Panel: a `Force` tickbox next to `Recompile` (remembered in EditorPrefs) instead of the `Force Recompile` button: with it ticked
  `Recompile` bypasses the compile cache; the `BHL/Force Recompile` menu item is still there

## [0.25.0] - 2026-11-05

### Changed
- BhlTask: a tick of an async function costs less (about 10 ns more than a pooled `Coroutine` per tick instead
  of 12 on .NET 8): the one continuation of a tick is kept without the queue lists

### Fixed
- BhlTask is thread safe for a VM per thread, as bhl: its pools are per thread (they were shared by all the
  threads), a foreign `Task` completed on another thread (no `SynchronizationContext`, e.g. in a worker thread)
  posts its result to the call under a lock instead of touching the queue of the call while it ticks

## [0.24.0] - 2026-11-05

### Changed
- bindgen: the `Generate Bindings` button of the Control Panel (shown when the project has `bhl_bindgen.json`
  next to bhl.proj) instead of the `BHL/Generate Bindings` menu item; it says when the bindings are up to date

## [0.23.0] - 2026-11-04

### Added
- bindgen: `[BhlBind(typeof(T))]` without names binds all the public and internal static methods of `T`,
  `Except = new[] { nameof(T.M), ... }` leaves some out; a method which can't be bound (generic,
  overloaded, of an unsupported type) fails the generation

### Changed
- bindgen: the generated code converts `any`, arrays and functions by the helpers of `UnityBHL.BindConv`
  instead of having their bodies inline, plain values are read as before; regenerate the bindings
- bindgen: the native list types are kept in typed fields (`NativeListTypeSymbol<T>`), an array
  argument no longer casts it on each call; their conversions are one expression lambdas
- bindgen: a native list type is defined by `NativeListTypeSymbol.DefineOnce(..)` of bhl instead of
  a generated block, which needs a bhl version having it
- `com.bitgames.bhl` 3.0.0-beta8: the generated bindings use its `NativeListTypeSymbol.DefineOnce`
  and `SetList`

### Fixed
- bindgen: a native function returning its array argument gives BHL its own array back
  (`NativeListTypeSymbol<T>.SetList` of bhl), it used to hand over the adapter released after the call

## [0.22.0] - 2026-11-04

### Added
- `Tools~/bindgen`: generates the canonical BHL bindings registration .cs (the format the BHL
  compiler reads) from C# declarations, parsing only: `[BhlBind]` binds static methods by name,
  `[BhlCustom]` interfaces declare custom functions and coroutines with hand written `Script_*`
  classes, `[BhlClass]` interfaces declare classes (members by signature or by `nameof`). The
  output is split by declarations file and into slices of 20, configured by `bhl_bindgen.json`
  next to bhl.proj. C# is read by a hand written parser of declarations only. The generator is in
  the Editor assembly (`Editor/BindGen`); the tool runs it from the console and needs the .NET SDK,
  `--parser=roslyn` uses Roslyn instead, `--parser=both` checks one by the other
- `BindGen` editor postprocessor: regenerates the bindings in-process, without the .NET SDK, when
  a file they're made of changes; `BHL/Generate Bindings` menu item
- `BitGames.BhlTask` asmdef (moved from the `com.bitgames.bhltask` package, namespace
  `BitGames.BHL` kept): C# functions bound as BHL coroutines by returning `BhlTask` or
  `BhlFinallyTask`, with its Roslyn analyzer; the iterator forms of the package (`BhlStep`,
  `IEnumerator<BhlStep>`) are dropped, async covers them; `ToBhlTask(UniTask)` only
  when the project has UniTask. bindgen binds such functions as coroutines by their return type

## [0.21.0] - 2026-10-08

### Changed
- Compile errors were shown in three places at once (Unity Console, the Control Panel's
  inline list, and `BHLErrorWindow`'s popup - the popup used to skip itself whenever the
  Control Panel happened to be open, since the Control Panel showed the same list
  inline). The Control Panel no longer shows errors inline; `BHLErrorWindow` is now the
  one popup, shown unconditionally, and still duplicates to Unity's Console as before.
- Control Panel: Recompile/Force Recompile buttons moved above the Settings section
  (previously below it), so they're reachable without the Settings foldout being open or
  scrolling past it.

## [0.20.0] - 2026-10-07

### Added
- `DrawModuleField`/`[BHLModuleField]` now red-tint the field when the typed name doesn't
  exactly match an existing module, same as `DrawFuncField`/`[BHLFuncField]` already did -
  previously a partial match showed completions below but the field itself gave no
  indication that the current value wasn't a real, committed module.

### Fixed
- `DrawFuncField`/`[BHLFuncField]` only red-tinted on an outright mismatch (`valid ==
  false`), not on `valid == null` (no module selected, or the module itself doesn't
  resolve) - so a symbol name typed in with no valid module behind it looked exactly as
  "fine" as a correct one. Now tinted whenever `valid != true` and something's actually
  been typed (still untinted while genuinely empty, same as before).

## [0.19.1] - 2026-10-07

### Changed
- Package description (`package.json`/`composer.json`, shown in Unity's Package Manager
  "About" window): "Unity SDK for BHL scripting typed language" -> "Unity SDK for BHL
  scripting language".

## [0.19.0] - 2026-10-07

### Changed
- `FindModuleCompletions`' directory-walk cache (added in 0.18.1) was a 2s TTL - it still
  re-walked in the background every 2s regardless of whether anything was actually
  typed or changed on disk. Replaced with a lazy, cache-until-invalidated approach (same
  as `ClassIntrospection`): the walk now runs once, on first use, and only re-runs if the
  search roots themselves change (e.g. `bhl.proj` repointed in Settings) or the new
  `BHLModuleBrowser.Invalidate()` is called explicitly.

### Added
- `DrawModuleField` now has a "Refresh" button next to the field, calling the new
  `Invalidate()` - the module list it draws from is cached (see above), so this is how a
  consumer recovers from a `.bhl` file added/removed outside Unity (nothing else would
  trigger a re-scan). `ScriptBHLInspector`'s fallback and `ATFWnd`'s Module field both
  get this for free.

## [0.18.1] - 2026-10-07

### Fixed
- `FindModuleCompletions` re-walked every `src_dirs`/`inc_dirs` root (recursively,
  matching `*.bhl`) on every call - cheap for a small project, but the walk visits every
  filesystem entry under each root, not just the matching ones, so a root containing tens
  of thousands of unrelated files (e.g. generated data living alongside real sources)
  made it genuinely slow. Since a consumer like `ATFWnd`'s Module field calls this on
  every OnGUI repaint (forced at ~10/sec via `Repaint()`), that was visible as general UI
  sluggishness in the whole window. The walk itself is now cached for 2s (keyed by the
  current search roots) - only the in-memory substring filter re-runs every call.

## [0.18.0] - 2026-10-07

### Added
- `ScriptBHL`'s own script icon (Inspector header, Hierarchy/Project rows, "Add
  Component" search) is now the BHL logo, assigned via `MonoImporter.SetIcon` on editor
  load (`ScriptBHLIconAssigner`) rather than a hand-edited `.meta`, and only when not
  already set.
- `BHLModuleBrowser.DrawMark` is now `public`, so a consumer with its own,
  differently-sourced picker (like `ScriptBHLInspector`'s Class field below) can still
  show the same icon.

### Changed
- `FindModuleFile`'s manual fallback search (combining the module name with each
  `GetSearchRoots()` entry) was redundant - `TryMapModuleToFile`/`IncludePath.
  TryIncludePaths` already searches those exact same roots the same way. Removed.
- `FindFuncCompletions`/`DrawFuncField` can also match class declarations within their
  (already known) module, gated by a new `BHLSymbolKind` filter (`All`/`Func`/`Class`,
  defaulting to `Func` to keep prior behavior; `func_pattern` still only constrains the
  `Func` half - class matching always uses the new `AnyClassPattern`). Dropdown rows show
  each result's kind when `All`.
- `ScriptBHLInspector`'s Class picker is now a type-to-search field with an autocomplete
  dropdown (via `BHLModuleBrowser.DrawCompletions`), instead of only a button opening a
  `GenericMenu` (still available via a "Browse..." button alongside it). Source stays
  `ClassIntrospection.GetAllClasses()` (compiled, `BHLComponent`-filtered), not a text
  scan - and since class names aren't unique across modules, the search text only
  filters the dropdown; it doesn't commit `ModuleName`/`ClassName` directly, only
  picking a specific (module, class) pair does.
- Reverted the whole-project symbol search (`FindSymbolCompletions`/`FindSymbolModule`/
  `DrawSymbolField`, added then removed within this same release) - it re-read and
  regex-scanned every `.bhl` file under `GetSearchRoots()` on every GUI call, which is
  expensive for a large project. Back to the cheaper two-step schema: pick a module first
  (`DrawModuleField`, just matches file paths - no file content read), then a symbol
  within that one already-known module (`DrawFuncField`, now also `BHLSymbolKind`-aware -
  see above). ATF's Run panel now draws Module and Function as two fields again instead
  of one combined row.

### Fixed
- `ScriptBHLInspector`'s no-compiled-classes fallback (Module/Class as plain fields)
  never actually had autocomplete - both were plain `PropertyField`s, just drawn with the
  same BHL icon mark as the real picker, which looked wired up but wasn't. Now uses
  `BHLModuleBrowser.DrawModuleField`/`DrawFuncField` (the latter with the `Class` kind),
  so Module autocompletes from file paths and Class scans the chosen module's file -
  still manually editable, now for real with working completions.
- `BHLModuleBrowser.GetSearchRoots` fell back to `bhl.proj`'s own containing folder when
  `inc_dirs` wasn't configured - a UnityBHL-specific special case that often isn't where
  scripts actually live. Now falls back to `src_dirs` instead, matching
  `ProjectConf.Setup()`'s own `inc_dirs`-falls-back-to-`src_dirs` convention.
- `FindFuncCompletions` only ever captured a symbol's bare name, ignoring any enclosing
  `namespace X { ... }` - a func/class declared inside one couldn't be found/resolved by
  its actual fully-qualified name (`Foo.Bar`). Scanning now tracks namespace nesting (via
  brace counting, with comments and string-literal contents stripped first so braces or
  keyword-looking text inside either don't corrupt it) and prefixes matches accordingly,
  same as `ClassIntrospection`'s compiled-symbol-table walk already did for the Class
  picker.

## [0.17.0] - 2026-10-06

### Added
- `BHLModuleBrowser` (Editor): reusable BHL module/function lookup and autocomplete -
  `FindModuleFile`, `FindModuleCompletions`, `FindFuncCompletions` (caller-supplied
  signature regex), `DrawCompletions` (layout and rect-based overloads), and composite
  `DrawModuleField`/`DrawFuncField` helpers (label + BHL mark + field + dropdown, and
  red-tint-on-invalid for func) for a plain `OnGUI()` caller. Extracted from ATF, which
  now just calls these instead of its own copy of this logic.
- `[BHLModuleField]`/`[BHLFuncField(moduleFieldName, funcPattern)]`: same autocomplete,
  declarative attributes for a serialized `string` field, via `PropertyDrawer`s in
  `Editor/BHLFieldDrawers.cs`.
- `EditorCompiler.Icon`/`IconSmall` are now `public` (were `internal`), so a consumer
  package in a different assembly can use the BHL logo mark too.

## [0.16.0] - 2026-09-30

### Changed
- `VMCreator.MakeVM` now caches and reuses its `Types` instance across calls (when
  explicit `Bindings` are configured) instead of running `Bindings.Register` on a fresh
  one every time - `Types` is a shared, read-mostly declaration catalog once populated,
  so this is safe, and skips redoing potentially-slow bindings registration per VM.

## [0.15.3] - 2026-09-30

### Fixed
- `CreateBHLScript`'s script-creation flow used `EndNameEditAction`/int instance IDs,
  replaced by `AssetCreationEndAction`/`EntityId` in Unity 6000.4 and turned into a
  compile error in 6000.6. Added a `CreateFileAction` shim that targets whichever API
  the running Unity version actually has.

## [0.15.2] - 2026-09-29

### Changed
- `BHL.Cleanup()` now clears `_lastBytecode` outside the Editor, so a compiled bytecode
  blob isn't held in memory past the VM that used it if nothing reloads one afterward.
  Editor-only exclusion: `EnsureVM()` there relies on `_lastBytecode` surviving `Cleanup()`
  (directly when domain reload is off, or via `Library/BHL/bhl.bytes` when it's on).

## [0.15.1] - 2026-09-29

### Changed
- Settings Inspector: "Postproc Env Vars" now shows below "Postproc sources" (was above).
- Compacted verbose toggle labels: "Recompile On File Changes" -> "Recompile On Changes",
  "Hot Reload On Recompile" -> "Hot Reload".
- Compacted verbose tooltip text across `Settings` fields and the Recompile/Force
  Recompile button tooltips - down to one short sentence each.

## [0.15.0] - 2026-09-29

### Added
- "Override Locally"/"Stop Overriding" button in the Settings Inspector/Control Panel:
  duplicates every `Settings` field into an `EditorPrefs`-backed copy
  (`Settings.IsOverriddenLocally`), which `Settings.Instance` then transparently returns
  instead of the shared `BHLSettings.asset` - lets a developer override any setting
  (e.g. `debugPort`, `postprocEnvVars`) on their own machine without touching the
  git-tracked asset. `EditorPrefs` key is namespaced per-project (via `Application.dataPath`),
  so it can't leak across other Unity projects on the same machine.

### Changed
- "Recompile On File Changes" is now a real `Settings` field
  (`recompileOnFileChanges`) instead of its own dedicated `EditorPrefs` key - it can now
  be a shared, git-tracked team default, while still supporting a per-developer override
  via the above.

## [0.14.0] - 2026-09-29

### Fixed
- `AutoCompileController` ("Recompile On File Changes") snapshotted `src_dirs` once
  when its watcher started, so editing `bhl.proj` (e.g. adding/removing a `src_dirs`
  entry) had no effect until the watcher was restarted (toggled off/on, or a Play Mode
  round-trip). It now also watches `bhl.proj` itself and restarts automatically when it
  changes. Restart also no longer risks two poll threads briefly running at once (each
  poll thread now gets its own `CancellationToken` instead of sharing one stop flag).

## [0.13.0] - 2026-09-29

### Changed
- `.bhl` files use the actual BHL logo as their Project window icon instead of a
  borrowed built-in icon.

### Added
- `EditorCompiler.IconSmall`: a flattened, opaque BHL logo variant for the `.bhl`
  list-view row icon.

### Fixed
- `.bhl`/`bhl.proj` icons let Unity's own default file icon show through at the edge;
  now drawn with a small overdraw margin to fully cover it.
- The `.bhl` icon also incorrectly applied to the `com.bitgames.bhl` package folder
  (its path happens to end in `.bhl`); folders are now excluded.

## [0.12.0] - 2026-09-29

### Added
- `EditorCompiler.Icon`: the BHL logo (`Editor/Icons/bhl_logo.png`), resolved via
  `PackageInfo.assetPath` so it works whether the package is embedded or resolved into
  `Library/PackageCache`. Shown in the `BHL/About` window next to its text, and as the
  `BHL Control Panel`/`BHL VM Stats` windows' own tab icon (`titleContent.image`, set
  every `OnGUI` frame rather than once in `OnEnable` - `GetWindow<T>(title)` replaces
  `titleContent` with a fresh title-only `GUIContent` right after creation, which
  otherwise wiped out an image set any earlier).
- `Settings.logVerbosity`: gates whether the compiler's per-pipeline-stage log lines are
  printed to Unity's console, exposed as a "Verbose Logs" toggle in the Settings
  Inspector/Control Panel. Off (0) by default. Progress-bar tracking
  (`UnityConsoleLogger.LastLine`) is unaffected either way - only console output is
  gated, so turning this off doesn't break the Recompile/Force Recompile progress bars.

## [0.11.1] - 2026-09-28

### Fixed
- `Runtime/Bindings/UnityBindings.bhl` declared its version-info function as
  `BindingsInfo` (plural) instead of the name `bhl` actually looks for,
  `ProjectConf.DefaultBindingsInfoScriptName` = `BindingInfo` - the mismatch meant
  nothing was ever discovered, so `bhl.proj`'s `unity` bindings entry always failed
  with "does not declare a version" wherever this `.bhl` mirror is used (LSP/CLI, which
  never load the Unity assembly's `UnityBindings.cs`).

## [0.11.0] - 2026-09-28

### Changed
- `bhl.proj` "Save" button no longer requires the edit to pass `ProjectConf.ReadFromFile`
  validation - only "Revert" did before. Validation can itself be wrong (e.g. the
  `TryParseProjList` swallowing bug just fixed), so it now just downgrades to a warning
  HelpBox instead of blocking the save.

### Fixed
- `CreateEmptyProj`'s generated `includes` entry, when the UnityBHL package resolves
  into `Library/PackageCache` (the normal git/registry-dependency case), was a
  directory-level wildcard with no `bhl.proj` filename appended - `ExpandIncludes`
  treats the last segment as a file match, so this always threw "did not match any
  existing file". Only affects newly-generated `bhl.proj` files going forward; an
  existing one created before this fix needs `/bhl.proj` appended to that `includes`
  entry by hand.

## [0.10.1] - 2026-09-28

### Fixed
- `SettingsInspector.TryParseProjList` silently swallowed `bhl.proj` parse/setup
  exceptions and fell back to an empty list, so a real problem showed up as the
  misleading "No src_dirs/postproc_sources configured" instead of the actual error -
  now shown in the HelpBox.

## [0.10.0] - 2026-09-28

### Changed
- Settings Inspector now saves the `BHLSettings` asset to disk right after any edit
  (`AssetDatabase.SaveAssetIfDirty`, scoped to just this asset) instead of waiting for
  Unity's own save cycle (focus loss, domain reload, Editor quit). The in-memory
  `Settings.Instance` already reflected edits immediately either way.

## [0.9.1] - 2026-09-28

### Fixed
- `SettingsInspector.DrawPathArray` NullReferenceException on `paths.Count` when
  `bhl.proj` has no `postproc_sources` (or doesn't exist yet) - `_cachedSrcDirs`/
  `_cachedPostprocSources` could be `null` rather than empty.

## [0.9.0] - 2026-09-25

### Added
- `BHL/Debug Mode` menu item: checkable toggle, mirroring the Control Panel's own
  toggle.

### Changed
- "Script sources"/"Postproc sources" are now collapsible dropdowns (one path per line)
  instead of a single array-literal line.
- "Debug Mode" toggle shows a warning HelpBox while enabled: Play Mode will block until a
  DAP debugger attaches on the configured port.
- Control Panel window title shows "BHL Control Panel (Debug)" while Debug Mode is on.

### Fixed
- `DebugServerController.Start` now uses the creating `BHL.VM` accessor instead of
  `TryGetVM`, so the debug server (and its "BHL Debugger" waiting dialog) actually
  attaches on Play Mode entry even if nothing else has touched `BHL.VM` yet.

## [0.8.0] - 2026-09-24

### Added
- `BHL.VM` auto-loads `Settings.bakedBundlePath` via `Resources.Load` on device if
  nothing else attached bytecode yet, deferring to a custom `IVMCreator`'s own bytecode
  source (`VM.Loader` already set) rather than overriding it.

### Changed
- `bakedBundlePath`'s Inspector label renamed to "Result Resource Path"; empty-field
  hint now shows an example path instead of the `result_file`-ignored note.

### Fixed
- The Editor's `Library/BHL/bhl.bytes` restore always overrides a custom VM factory's
  bytecode (unlike the new device auto-load above) - it exists to carry the freshest
  recompiled bytecode across a domain reload, not to act as a deferential fallback.

## [0.7.0] - 2026-09-24

### Changed
- `Settings.hotReloadOnRecompile` defaults to off again.

### Fixed
- `Library/BHL/bhl.bytes` is now deleted right after being read, so it can't serve a
  stale compile (Recompile On Play off) or shadow a separate CLI/CI build's output.
- "Recompile On Play" now actually gates whether Play Mode compiles at all, instead of
  just toggling cache-bypass on a compile that ran unconditionally.

## [0.6.0] - 2026-09-24

### Added
- `BHL/About` menu item: package description and UnityBHL/BHL versions.

## [0.5.0] - 2026-09-24

### Added
- `Settings.hotReloadOnRecompile`: Recompile/Force Recompile can migrate already-running
  `ScriptBHL` instances in place (`BHL.ReloadModules`) instead of just swapping bytecode
  for future loads. Defaulted on (later reverted to off, see 0.7.0).

## [0.4.0] - 2026-09-24

### Added
- Control Panel footer also shows the `bhl` runtime version (`bhl.Version.Name`).

## [0.3.0] - 2026-09-24

### Fixed
- Control Panel's Recompile/Force Recompile always use the same modal progress bar as
  the `BHL/Recompile` menu items, instead of an inline bar that only fell back to modal
  when the window was closed.

## [0.2.0] - 2026-09-24

### Added
- Control Panel footer shows the resolved UnityBHL package version
  (`PackageInfo.FindForAssembly`).

## [0.1.1] - 2026-09-23

### Changed
- Tidied up `package.json`/`composer.json` `displayName` and `description`.

## [0.1.0] - 2026-09-18

Initial release.

### Added
- `ScriptBHL` MonoBehaviour: attaches a BHL script class instance to a GameObject,
  configures its fields from the Inspector, and ticks it every frame.
- `BHLRuntime`: lazy VM singleton, compiles `.bhl` sources and reloads changed modules
  while in Play Mode.
- `BHLInstanceRegistry`: tracks live `ScriptBHL` instances per module for reload
  migration.
- Editor-time hot reload via `BHLAssetPostprocessor`, watching `.bhl` asset changes.
- Basic Unity bindings module (`unity` - `Vector3`, `Quaternion`).
- `NO_UNITY` build: `Runtime/UnityBHL.csproj` compiles a Unity-independent subset as a
  plain .NET assembly, for headless/server consumers.
- `BHL.Reset()`: public alias for the internal lazy-state cleanup.
- `BHLRuntimeException`: combines a caught exception with a live `VM.Fiber`'s BHL-side
  stack trace.
- `BHLProjectConfig`: a resolved `bhl.proj`'s module->source-file mapping, plus raw
  `inc_dirs`/`src_dirs`/`defines`/`result_file`.
- `Settings` moved from `Editor/` to `Runtime/`, gained a lazily-parsed `BhlProj`
  property.
- `VMCreator` takes an optional `IUserBindings` for explicit VM construction.
- `PostprocBridge`: mirrors `bhl.proj`'s `postproc_sources` into a generated, Editor-only
  asmdef referencing `bhl`, so Unity compiles postproc code itself and `bhl`'s
  `AppDomainPostProcessor` can find it by assembly name - a prebuilt `postproc_dll`
  loaded via reflection can never satisfy `IFrontPostProcessor` here, since Unity
  compiles `bhl` from source into its own assembly. Generates a `csc.rsp` defining
  `BHL_POSTPROC`. Synced on every compile; only rewrites changed files.
- `Settings.postprocEnvVars`: name/value pairs applied via
  `Environment.SetEnvironmentVariable` before every Editor compile, for
  `postproc_sources` code that needs a CLI/CI build's own env vars. Supports
  `$(DATA_PATH)` expansion.
- Control Panel: "Force Recompile" next to "Recompile", bypassing `bhl`'s compile cache.
- `Settings.postprocAsmdefDir`: where `PostprocBridge` generates its asmdef.
- `Settings.forceRecompileOnPlay`: bypasses the compile cache on Play Mode entry too.
- `BHL/Force Recompile` menu item.
- `PostprocBridge.Clear`: deletes the generated postproc asmdef folder on demand.
- `BHL/VM Stats` window: per-VM pool/exec stats split out of the Control Panel.

### Changed
- `BHL/Recompile`/`Force Recompile` show a live-updating progress bar (derived from the
  compiler's log lines) instead of a static "Compiling..." bar.
- Explicit menu priorities so `Control Panel` < `Recompile` < `Force Recompile` always
  sort in that order.
- Settings Inspector: Debug Port moved to the top.
- Control Panel's "Hot Recompile" renamed to "Recompile"; it and "Force Recompile" now
  also bake to `bakedBundlePath` if set.
- `BHL/Rebuild and Bake` menu item renamed to `BHL/Recompile`.
- Control Panel: "Auto On File Changes" renamed to "Auto Recompile On File Changes",
  moved inside the "Settings" foldout.
- `SettingsInspector` split into `DrawMainFields`/`DrawResultPath` so the Control Panel
  can interleave its own toggle between them.

### Fixed
- `EditorCompiler.Compile` now applies `bhl.proj`'s postprocessing - previously silently
  ignored (`CompileConf.postproc` defaulted to `EmptyPostProcessor`).
- `BHL/Recompile` actually forced a full, cache-bypassing rebuild despite its name
  matching the Control Panel's plain "Recompile" button.
