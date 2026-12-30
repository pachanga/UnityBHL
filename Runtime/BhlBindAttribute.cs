using System;
using System.Diagnostics;

namespace UnityBHL
{
//NOTE: the attributes are read (not compiled) by the bindings generator. Conditional: they may be put
//      on runtime code and declarations, but a player build carries no attribute data

//NOTE: [BhlBind], in two forms:
//      - on a static method found in the sources: binds it as the BHL function named as the method,
//        or [BhlBind("Name")] as Name: [BhlBind] public static void Vibrate(..);
//      - on a class or an interface of a declarations file: binds the listed static methods of the type,
//        [BhlBind(typeof(Script), nameof(Script.Vibrate))]; without names - all its public and internal
//        static methods but the Except ones: [BhlBind(typeof(HapticsBind), Except = new[] { nameof(HapticsBind.Helper) })].
[Conditional("UNITY_EDITOR")]
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class | AttributeTargets.Interface, AllowMultiple = true)]
public class BhlBindAttribute : Attribute
{
  public string[] Except;

  public BhlBindAttribute() {}

  public BhlBindAttribute(string name) {}

  public BhlBindAttribute(Type type, params string[] names) {}
}

//NOTE: on a hand written partial class: the coroutine BHL function declared by the class itself, named as the class
//      or 'name', its arguments are the parameters of Init(VM.ExecState exec, ..) after exec, its result is 'Returns'
//      passed to the generated ReturnValue(exec, ..); the generator adds the rest (reading the args, Tick, Destruct).
//      On a func-typed parameter (Action, Func<..>): a coroutine func
[Conditional("UNITY_EDITOR")]
[AttributeUsage(AttributeTargets.Parameter | AttributeTargets.Class)]
public class BhlCoroutineAttribute : Attribute
{
  public Type Returns;

  public BhlCoroutineAttribute() {}

  public BhlCoroutineAttribute(string name) {}
}

//NOTE: how a value type's value is kept in a Val - see [BhlClass]'s ValueType
public enum ValueTypeEncoding
{
  //NOTE: not a value type: the object lives in Val.obj and a variable which was never assigned is null
  None = 0,
  //NOTE: in the Val's own numbers when the layout fits there, else in a pooled holder - whichever
  //      is the cheapest of the two, which is not observable from a script: neither allocates on a
  //      write and neither is ever null. Use Inline to be told rather than accommodated
  Auto,
  //NOTE: in the Val's own numbers, and nothing else will do: the layout is the [BhlStored] properties,
  //      which it won't guess and must be given, and anything which doesn't fit in the Val is an error
  //      rather than a quiet fall back to a holder. Worth asking for when the type is small and hot
  //      enough that growing past the Val's 4 numbers is a regression rather than a detail
  Inline,
  //NOTE: in the Val's own numbers, by the project's Val.Encode(T) and Val.Decode(ref T) (@bhl_custom_rw in meta)
  Custom,
  //NOTE: in a pooled ValHolder<T> beside the Val (POD in meta) - nothing is boxed, a write goes
  //      straight through unless somebody else holds the value, and then into its own copy
  Pooled,
}

//NOTE: the interface declares the BHL class of the native type, named as the interface or 'name' (in a namespace of
//      their own the interfaces don't hide the native types they're named after): its properties are fields
//      ({ get; set; } tell what BHL may do), its methods are called on the native object ([BhlStatic] ones on its type).
//      'members' bind members read from the sources, signatures included:
//      nameof(T.Member) - a field, property or method (a static one too) of the native type T itself,
//      nameof(Script.<Name>_Method) - the static method taking T self first, bound as Method; a static method with a
//      body of the interface itself is bound so too (of T first) or as a static one
[Conditional("UNITY_EDITOR")]
[AttributeUsage(AttributeTargets.Interface)]
public class BhlClassAttribute : Attribute
{
  //NOTE: the BHL name of the parent class declared elsewhere (e.g. by meta); a [BhlClass] one is the interface's base
  public string Parent;
  //NOTE: BHL may create the object with new(), the native type needs a parameterless constructor
  public bool New;
  //NOTE: the BHL names of the interfaces the class implements declared elsewhere; [BhlInterface] ones are the bases
  public string[] Implements;
  //NOTE: a value type, and how its value is kept in a Val:
  //      ValueType = ValueTypeEncoding.Auto | Inline | Custom | Pooled. An Auto, Inline or Custom one
  //      lives in the Val itself and so is never null, which the type checker knows (is_value_type);
  //      a Pooled one lives beside it in a holder, and says what its zero is so it is never null either.
  //      Which properties the value is, is guessed unless [BhlStored] says so
  public ValueTypeEncoding ValueType;

  public BhlClassAttribute(Type type, params string[] members) {}

  public BhlClassAttribute(string name, Type type, params string[] members) {}
}

//NOTE: binds a native enum as the BHL enum named after it, or 'name'. Put on any declarations type as
//      a carrier - its own name means nothing, so one type can carry as many as it likes:
//      [BhlEnum(typeof(EnumHapticFeedback))]
//      [BhlEnum("Platform", typeof(EnumPlatform))]
//      interface Enums {}
//      The values come from the enum in the sources, named and numbered as C# has them, so there is
//      no second list to keep in step. The generated code checks them against the native enum at
//      startup outside a release build, which is what catches the two drifting apart
[Conditional("UNITY_EDITOR")]
[AttributeUsage(AttributeTargets.Interface | AttributeTargets.Class, AllowMultiple = true)]
public class BhlEnumAttribute : Attribute
{
  public BhlEnumAttribute(Type type) {}

  public BhlEnumAttribute(string name, Type type) {}
}

//NOTE: the struct declares a BHL attribute, '@name(args)' on a script's class, function, field..,
//      named as the struct or 'name' ("ui.range" is 'range' of the BHL namespace 'ui'). Its public
//      fields in the order written are the arguments: a bool, a number, a string or an enum, which is
//      all BHL takes there - constants - and every one of them is to be given, there are no defaults:
//      [BhlAttr] struct export {}
//      [BhlAttr("ui.range")] struct Range { public float min, max; }
//      The host reads it back from a symbol into the same struct, by the generated extension:
//      if(field.TryGetAttr(out Range r)) ..
//      Needs bhl 3.0.0-beta47
[Conditional("UNITY_EDITOR")]
[AttributeUsage(AttributeTargets.Struct)]
public class BhlAttrAttribute : Attribute
{
  public BhlAttrAttribute() {}

  public BhlAttrAttribute(string name) {}
}

//NOTE: the interface declares the BHL interface of the native interface type, named as the interface or 'name':
//      its methods are called on the object as the native interface, whichever class implements it:
//      [BhlInterface(typeof(UIWidgets.IUIWidget))] interface IUIWidget { void UpdateStaticData(); }
[Conditional("UNITY_EDITOR")]
[AttributeUsage(AttributeTargets.Interface)]
public class BhlInterfaceAttribute : Attribute
{
  //NOTE: the BHL names of the interfaces it inherits declared elsewhere; [BhlInterface] ones are the bases
  public string[] Inherits;

  public BhlInterfaceAttribute(Type type) {}

  public BhlInterfaceAttribute(string name, Type type) {}
}

//NOTE: on a System.Type or a bhl.IType parameter: the function is generic in BHL, the parameter gets the actual type of T (or 'name')
//      and isn't an argument there. [return: BhlType("T")] makes the result a T, the object returned is checked to be one:
//      [BhlBind] [return: BhlType("T")] public static Window UIFind([BhlTypeParam] Type type) - UIFind<ShopWindow>()
//      A System.Type is the C# type of T, one without it (int, a script's class) is an error of the call.
//      Needs generics of bhl
[Conditional("UNITY_EDITOR")]
[AttributeUsage(AttributeTargets.Parameter)]
public class BhlTypeParamAttribute : Attribute
{
  public BhlTypeParamAttribute() {}

  public BhlTypeParamAttribute(string name) {}
}

//NOTE: the BHL class of a parameter, a return value ([return: BhlType("IList")]) or a [BhlClass] property rather than
//      its C# type's own BHL type, e.g. a C# IList as the IList class of System.Collections.IList rather than []any,
//      FInt as M3FInt declared elsewhere.
//      [BhlType(typeof(Action<int>))] on a VM.FuncPtr parameter: the BHL func type of the func the parameter is
//      (released after the call, of a coroutine when it ends)
[Conditional("UNITY_EDITOR")]
[AttributeUsage(AttributeTargets.Parameter | AttributeTargets.ReturnValue | AttributeTargets.Property)]
public class BhlTypeAttribute : Attribute
{
  public BhlTypeAttribute(string name) {}

  public BhlTypeAttribute(Type type) {}
}

//NOTE: the BHL default of a parameter which can't be a C# one, not a compile-time constant ([BhlDefault("M3Pos.None")]):
//      the expression is the value of the argument when BHL leaves it out, the C# parameter itself has no default
[Conditional("UNITY_EDITOR")]
[AttributeUsage(AttributeTargets.Parameter)]
public class BhlDefaultAttribute : Attribute
{
  public BhlDefaultAttribute(string expr) {}
}

//NOTE: the native member of a [BhlClass] or [BhlInterface] property or method, if it's named differently
[Conditional("UNITY_EDITOR")]
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Method)]
public class BhlNativeAttribute : Attribute
{
  public BhlNativeAttribute(string member) {}
}

//NOTE: a [BhlClass] property which is the value's storage, so ValueType = Auto | Inline keeps it in one
//      of the Val's numbers: [BhlStored] float x { get; set; }. Inline requires them, Auto takes them
//      if they are there. Mark all of them or none - marking none leaves the layout to be
//      guessed from the { get; set; } properties which aren't [BhlNative] ones, as a declaration written
//      before this attribute is.
//      Mark what the value IS, not what is nice to have at hand: these properties are the whole of it,
//      so anything not marked is reconstructed from them. A property computed from the others
//      (Quaternion.eulerAngles) must stay unmarked however much it looks like part of the value - marking
//      it would make the derived value the stored one and lose what it was derived from. The opposite
//      case is why marking exists at all: a stored field bound under another name ([BhlNative], which the
//      guess always skips) can only get into the layout by being marked
[Conditional("UNITY_EDITOR")]
[AttributeUsage(AttributeTargets.Property)]
public class BhlStoredAttribute : Attribute {}

//NOTE: a [BhlClass] method bound as a static method of the class, called on the native type, as
//      UnityEngine.PlayerPrefs.GetInt(..): an interface can't declare it static (C# 9). A static method of
//      a type of the sources is named in the members instead, nameof(T.Method)
[Conditional("UNITY_EDITOR")]
[AttributeUsage(AttributeTargets.Method)]
public class BhlStaticAttribute : Attribute {}

//NOTE: a [BhlClass] method which is a constructor of the class, 'new Unit("orc", 7)' in BHL. Its own name means
//      nothing, and there may be several as long as their arguments differ:
//      [BhlCtor] void New(string name, int hp);     - the native constructor of these arguments, new T(name, hp)
//      [BhlCtor] static T Make(UnitConf conf) => .. - the object is made by the body, for what isn't a constructor
//      Once there is one, BHL's 'new Unit' and '{..}' need the one without arguments: New = true is it, as before.
//      A parameter can't have a default, an overload says the same. Needs bhl 3.0.0-beta51
[Conditional("UNITY_EDITOR")]
[AttributeUsage(AttributeTargets.Method)]
public class BhlCtorAttribute : Attribute {}

//NOTE: a [BhlClass] method bound as a static method of the class and also as the BHL operator overload 'op'
//      ("==", "+", ..): both call the C# operator of its two arguments, it returns a value:
//      [BhlOp("==")] bool Equals(UnityEngine.Object a, UnityEngine.Object b);
[Conditional("UNITY_EDITOR")]
[AttributeUsage(AttributeTargets.Method)]
public class BhlOpAttribute : Attribute
{
  public BhlOpAttribute(string op) {}
}
}
