using System;
using System.Collections;
using System.Collections.Generic;
using UnityBHL;
using UnityEngine;
using bhl;

//NOTE: a declarations file of the fixtures (BhlClass/BhlInterface/BhlCoroutine/BhlBind(typeof) make it one):
//      the shapes the generator supports, including the ones a real project doesn't happen to use - the whole
//      point of checking the hand parser against Roslyn is the corners nobody writes by accident
namespace Fixtures.Decls
{

//NOTE: binds the listed static methods of a type of the sources
[BhlBind(typeof(Fixtures.Src.Script), nameof(Fixtures.Src.Script.Plain), nameof(Fixtures.Src.Script.WithDefaults))]
interface ScriptBinds
{}

//NOTE: all the public and internal static methods but the Except ones
[BhlBind(typeof(Fixtures.Src.AllBinds), Except = new[] { nameof(Fixtures.Src.AllBinds.Skipped) })]
interface AllBinds
{}

//NOTE: a renamed function, and one in a BHL namespace
[BhlBind(typeof(Fixtures.Src.Script), nameof(Fixtures.Src.Script.Renamed))]
interface RenamedBinds
{}

//NOTE: a class: properties are fields (get/set tell what BHL may do), methods are called on the object
[BhlClass(typeof(Fixtures.Src.Unit), nameof(Fixtures.Src.Unit.Hp), nameof(Fixtures.Src.Unit.Move))]
interface Unit
{
  int Level { get; }
  string Name { get; set; }
  float Speed { set; }

  void Stop();
  int Damage(int amount, float scale);
  [BhlNative("InternalHeal")] void Heal(int amount);
  [BhlStatic] Fixtures.Src.Unit Spawn(string kind);
  [BhlOp("==")] bool Equals(Fixtures.Src.Unit a, Fixtures.Src.Unit b);
  [return: BhlType("IList")] IList Items();
  //NOTE: [BhlType(typeof(T))] names the BHL func type of a VM.FuncPtr parameter
  void Aim([BhlType(typeof(Action<int>))] VM.FuncPtr onDone);
  void Place([BhlDefault("M3Pos.None")] Fixtures.Src.M3Pos pos);
}

//NOTE: New, Parent and Implements
[BhlClass(typeof(Fixtures.Src.Bag), New = true, Parent = "Container", Implements = new[] { "IStorage" })]
interface Bag
{
  int Count { get; }
}

//NOTE: constructors: the native one of these arguments, an overload, and one made by a body - whose first
//      parameter of the native type is an argument, not self as it is of a method
[BhlClass(typeof(Fixtures.Src.Hero), nameof(Fixtures.Src.Hero.Name))]
interface Hero
{
  [BhlCtor] void New(string name, int hp);
  [BhlCtor] void New(Fixtures.Src.Hero other);
  [BhlCtor] static Fixtures.Src.Hero Make(VM vm, float seed) => new Fixtures.Src.Hero("seeded", (int)seed);
}

//NOTE: a named class, the interface doesn't hide the native type
[BhlClass("Vec", typeof(Fixtures.Src.Vec), nameof(Fixtures.Src.Script.Vec_Length))]
interface VecDecl
{
  float X { get; set; }
  float Y { get; set; }
}

//NOTE: kept beside the Val in a pooled holder - the one encoding whose value isn't in the Val's
//      own numbers, and the only one whose methods change it through a ref rather than a copy
[BhlClass(typeof(Fixtures.Src.Pod), New = true, ValueType = ValueTypeEncoding.Pooled)]
interface Pod
{
  int A { get; set; }
  void Bump(int by);
}

//NOTE: kept in the Val itself, its codecs generated from the properties
[BhlClass(typeof(Fixtures.Src.Coord), ValueType = ValueTypeEncoding.Auto)]
interface Coord
{
  float X { get; set; }
  float Y { get; set; }
}

//NOTE: kept in the Val itself, the project's own Val.Encode/Val.Decode
[BhlClass(typeof(Fixtures.Src.Spot), ValueType = ValueTypeEncoding.Custom)]
interface Spot
{
  float X { get; set; }
  float Y { get; set; }
}

//NOTE: an interface of a native interface
[BhlInterface(typeof(Fixtures.Src.IWidget))]
//NOTE: a [BhlInterface] declares methods only (and Inherits), unlike a [BhlClass]
interface IWidget
{
  void Refresh();
  void SetVisible(bool on);
}

[BhlInterface("INamedWidget", typeof(Fixtures.Src.INamedWidget), Inherits = new[] { "IWidget" })]
interface INamedWidget
{
  string Title();
}

//NOTE: attributes for scripts: no arguments, a given name in a BHL namespace, several fields of one
//      declaration, an enum, and members which aren't arguments at all
[BhlAttr]
struct export {}

[BhlAttr("ui.range")]
struct Range
{
  public float min, max;
  internal Fixtures.Src.M3Pos pos;
  public string hint;
  public bool strict;
  public const int Limit = 3;
  static int counter;
  public bool Fits(float v) => v >= min && v <= max;
}

}
