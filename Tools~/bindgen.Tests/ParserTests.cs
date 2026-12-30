using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using NUnit.Framework;

//NOTE: runs the real Generator with BothParser, as 'bindgen --parser=both' used to: the generator drives the
//      two passes (ParseDecls over the declarations files, then ParseSource over the rest) itself, so the test
//      checks the parsers on the sequence a real run has, not on one made up here
[TestFixture]
public class ParserTests
{
  static string FixturesDir
  {
    get
    {
      //NOTE: from the test assembly back to the sources: the fixtures are read as a real project's are
      var dir = TestContext.CurrentContext.TestDirectory;
      for(var d = new DirectoryInfo(dir); d != null; d = d.Parent)
      {
        var candidate = Path.Combine(d.FullName, "Fixtures", "bhl_bindgen.json");
        if(File.Exists(candidate))
          return Path.GetDirectoryName(candidate);
      }
      throw new FileNotFoundException("Fixtures/bhl_bindgen.json not found above " + dir);
    }
  }

  static List<Config> LoadFixtureConfig(string result_dir)
  {
    var opts = new JsonSerializerOptions { IncludeFields = true, ReadCommentHandling = JsonCommentHandling.Skip };
    var confs = Config.LoadAll(Path.Combine(FixturesDir, "bhl_bindgen.json"),
      json => JsonSerializer.Deserialize<Config>(json, opts));
    //NOTE: nothing of the fixtures is written, the generated code isn't what's checked here
    foreach(var conf in confs)
      conf.result_dir = result_dir;
    return confs;
  }

  static string Run(ICsParser parser)
  {
    var result_dir = Path.Combine(Path.GetTempPath(), "bindgen_tests_" + Guid.NewGuid().ToString("N"));
    try
    {
      return new Generator(LoadFixtureConfig(result_dir), parser).Run().summary;
    }
    finally
    {
      if(Directory.Exists(result_dir))
        Directory.Delete(result_dir, true);
    }
  }

  //NOTE: the check itself: BothParser throws a GenException naming the file and the differing line of the
  //      model dump when the hand parser and Roslyn disagree about anything in the fixtures
  [Test]
  public void HandParserMatchesRoslyn()
  {
    var defines = LoadFixtureConfig("unused").Last().defines;
    Assert.DoesNotThrow(() => Run(new BothParser(new HandParser(defines), new RoslynParser(defines))));
  }

  //NOTE: a ValueType is what makes a class a value type - never null, so the type checker refuses
  //      'x == null' on it. A class bound without one stays an ordinary nullable object, whichever
  //      way its native type is declared in C#
  [Test]
  public void ValueTypeClassesAreMarkedAndOthersAreNot()
  {
    var result_dir = Path.Combine(Path.GetTempPath(), "bindgen_tests_" + Guid.NewGuid().ToString("N"));
    try
    {
      var confs = LoadFixtureConfig(result_dir);
      new Generator(confs, new HandParser(confs.Last().defines)).Run();

      var marked = new SortedSet<string>();
      var plain = new SortedSet<string>();
      var block = new Regex(@"var cl = new ClassSymbolNative\((?<body>.*?)types\.ns\.Define\(cl\);",
        RegexOptions.Singleline);
      //NOTE: the last quoted string before the super class argument is the BHL name - the Origin
      //      before it carries the declaration's file path, quotes and all
      var name = new Regex(@"""(?<n>[^""]*)""\s*,\s*(?:new ProxyType\(\)|types\.T\()");

      foreach(var file in Directory.GetFiles(result_dir, "*.cs"))
      {
        foreach(Match m in block.Matches(File.ReadAllText(file)))
        {
          var body = m.Groups["body"].Value;
          var n = name.Match(body).Groups["n"].Value;
          (body.Contains("cl.is_value_type = true;") ? marked : plain).Add(n);
        }
      }

      Assert.That(marked, Is.EquivalentTo(new[] { "Coord", "Pod", "Spot" }),
        "marked: " + string.Join(",", marked) + " plain: " + string.Join(",", plain));
      Assert.That(plain, Does.Contain("Bag"), "a class which isn't a value type stays nullable");
      //NOTE: Vec is a native struct bound as an ordinary class - a struct on the C# side doesn't
      //      make it a value type to BHL, only the declaration does
      Assert.That(plain, Does.Contain("Vec"), "a struct bound without ValueType stays nullable");
    }
    finally
    {
      if(Directory.Exists(result_dir))
        Directory.Delete(result_dir, true);
    }
  }

  //NOTE: what each spelling means, both parsers. The legacy ones keep behaving as they did and are
  //      deliberately NOT value types: a project upgrades the package without its bindings changing
  //      - "in Val", "pooled", "is a value type"
  [TestCase("ValueType = ValueTypeEncoding.Auto",   true,  false, true)]
  [TestCase("ValueType = ValueTypeEncoding.Inline", true,  false, true)]
  [TestCase("ValueType = ValueTypeEncoding.Custom", true,  false, true)]
  [TestCase("ValueType = ValueTypeEncoding.Pooled", false, true,  true)]
  [TestCase("ValueType = UnityBHL.ValueTypeEncoding.Pooled", false, true, true)]
  [TestCase("",                                     false, false, false)]
  public void EachSpellingMeansWhatItMeant(string attr_args, bool in_val, bool pooled, bool is_value_type)
  {
    var src = @"
using UnityBHL;
namespace Fx
{
[BhlClass(typeof(Fx.Thing)" + (attr_args.Length > 0 ? ", " + attr_args : "") + @")]
interface Thing
{
  float X { get; set; }
}
}
";
    foreach(var parser in new ICsParser[] { new HandParser(new List<string>()), new RoslynParser(new List<string>()) })
    {
      var decls = new CsDecls();
      parser.ParseDecls("decls.cs", src, decls);
      Assert.That(decls.Classes.Count, Is.EqualTo(1), parser.GetType().Name);
      var c = decls.Classes[0];
      var who = $"{parser.GetType().Name}: [{attr_args}]";
      Assert.That(c.InVal(), Is.EqualTo(in_val), who + " InVal");
      Assert.That(c.Pooled(), Is.EqualTo(pooled), who + " Pooled");
      Assert.That(c.IsValueType(), Is.EqualTo(is_value_type), who + " IsValueType");
    }
  }

  //NOTE: a generation over declarations written for the one test: what a codec comes out as, and what a
  //      declaration which can't have one is told, neither of which the shared fixtures can hold - they
  //      have to parse and generate. Returns everything generated - the codecs land in register.cs and the
  //      holders in the file of the declarations - and throws what the generator throws
  static string Generate(string decls_src, string sources_src, string conf_extra = "")
  {
    var dir = Path.Combine(Path.GetTempPath(), "bindgen_decls_" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    try
    {
      File.WriteAllText(Path.Combine(dir, "Decls.cs"), decls_src);
      File.WriteAllText(Path.Combine(dir, "Sources.cs"), sources_src);
      var conf_path = Path.Combine(dir, "bhl_bindgen.json");
      File.WriteAllText(conf_path,
        "{ \"namespace\" : \"T.Bind\", \"register_class\" : \"T_Bindings\", \"sources\" : [ \"*.cs\" ], \"result_dir\" : \"out\"" + conf_extra + " }");
      var opts = new JsonSerializerOptions { IncludeFields = true, ReadCommentHandling = JsonCommentHandling.Skip };
      var confs = Config.LoadAll(conf_path, json => JsonSerializer.Deserialize<Config>(json, opts));
      foreach(var conf in confs)
        conf.result_dir = Path.Combine(dir, "out");
      new Generator(confs, new HandParser(confs.Last().defines)).Run();
      //NOTE: the Origin of every declaration is its path, so two runs are only comparable without it
      return string.Join("\n", Directory.GetFiles(Path.Combine(dir, "out"), "*.cs").OrderBy(f => f, StringComparer.Ordinal)
        .Select(File.ReadAllText)).Replace(dir, "<dir>");
    }
    finally
    {
      if(Directory.Exists(dir))
        Directory.Delete(dir, true);
    }
  }

  [Test]
  public void EntryClassRegistersTheConfigAfterTheOnesItIncludes()
  {
    var dir = Path.Combine(Path.GetTempPath(), "bindgen_entry_" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(Path.Combine(dir, "pkg"));
    try
    {
      File.WriteAllText(Path.Combine(dir, "pkg", "bhl_bindgen.json"),
        "{ \"namespace\" : \"Pkg.Bind\", \"register_class\" : \"Pkg_Bindings\", \"result_dir\" : \"out\", \"entry_class\" : \"Ignored\" }");
      var conf_path = Path.Combine(dir, "bhl_bindgen.json");
      File.WriteAllText(conf_path,
        "{ \"namespace\" : \"T.Bind\", \"register_class\" : \"T_Bindings\", \"result_dir\" : \"out\", " +
        "\"entry_class\" : \"T_Entry\", \"includes\" : [ \"pkg/bhl_bindgen.json\" ] }");
      var opts = new JsonSerializerOptions { IncludeFields = true, ReadCommentHandling = JsonCommentHandling.Skip };
      var confs = Config.LoadAll(conf_path, json => JsonSerializer.Deserialize<Config>(json, opts));
      new Generator(confs, new HandParser(confs.Last().defines)).Run();

      Assert.That(File.Exists(Path.Combine(dir, "pkg", "out", Generator.EntryFile)), Is.False);
      var entry = File.ReadAllText(Path.Combine(dir, "out", Generator.EntryFile));
      Assert.That(entry.Split('\n')[0], Is.EqualTo(Generator.EntryHeader).And.Not.EqualTo(Generator.Header));
      Assert.That(entry, Does.Contain("namespace T.Bind {"));
      Assert.That(entry, Does.Contain("public class T_Entry : IUserBindings"));
      Assert.That(entry, Does.Contain(
        "    UnityBHL.UnityBindings.RegisterBegin(types);\n" +
        "    Pkg.Bind.Pkg_Bindings.RegisterBegin(types);\n" +
        "    T.Bind.T_Bindings.RegisterBegin(types);\n" +
        "\n" +
        "    UnityBHL.UnityBindings.RegisterEnd(types);\n" +
        "    Pkg.Bind.Pkg_Bindings.RegisterEnd(types);\n" +
        "    T.Bind.T_Bindings.RegisterEnd(types);\n"));

      //no entry without the field, a stale one is removed
      File.WriteAllText(conf_path,
        "{ \"namespace\" : \"T.Bind\", \"register_class\" : \"T_Bindings\", \"result_dir\" : \"out\", \"includes\" : [ \"pkg/bhl_bindgen.json\" ] }");
      confs = Config.LoadAll(conf_path, json => JsonSerializer.Deserialize<Config>(json, opts));
      new Generator(confs, new HandParser(confs.Last().defines)).Run();
      Assert.That(File.Exists(Path.Combine(dir, "out", Generator.EntryFile)), Is.False);
    }
    finally
    {
      Directory.Delete(dir, true);
    }
  }

  //NOTE: pkg <- mid <- the config itself; own is a list nobody else uses
  [Test]
  public void ListAndMapTypesOfAnIncludedConfigAreNotDefinedAgain()
  {
    var dir = Path.Combine(Path.GetTempPath(), "bindgen_lists_" + Guid.NewGuid().ToString("N"));
    try
    {
      string Conf(string name, string ns, string sources, string includes)
      {
        Directory.CreateDirectory(Path.Combine(dir, name));
        File.WriteAllText(Path.Combine(dir, name, "Bind.cs"),
          "using System.Collections.Generic; using UnityBHL;\nnamespace " + ns + " {\npublic static partial class Script {\n" + sources + "\n}\n}\n");
        var path = Path.Combine(dir, name, "bhl_bindgen.json");
        File.WriteAllText(path, "{ \"namespace\" : \"" + ns + "\", \"register_class\" : \"" + name + "_Bindings\", \"sources\" : [ \"Bind.cs\" ], " +
          "\"result_dir\" : \"out\", \"includes\" : [ " + includes + " ] }");
        return path;
      }

      Conf("pkg", "Pkg.Bind",
        "[BhlBind] public static IList<int> PkgInts() => null;\n" +
        "[BhlBind] public static IDictionary<string, int> PkgMap() => null;", "");
      Conf("mid", "Mid.Bind",
        "[BhlBind] public static IList<int> MidInts() => null;\n" +
        "[BhlBind] public static IList<string> MidStrings() => null;", "\"../pkg/bhl_bindgen.json\"");
      var top = Conf("top", "Top.Bind",
        "[BhlBind] public static IList<int> TopInts(IList<string> strings) => null;\n" +
        "[BhlBind] public static IDictionary<string, int> TopMap() => null;\n" +
        "[BhlBind] public static IList<float> TopFloats() => null;", "\"../mid/bhl_bindgen.json\"");

      var opts = new JsonSerializerOptions { IncludeFields = true, ReadCommentHandling = JsonCommentHandling.Skip };
      var confs = Config.LoadAll(top, json => JsonSerializer.Deserialize<Config>(json, opts));
      new Generator(confs, new HandParser(confs.Last().defines)).Run();

      string Out(string name) => string.Join("\n", Directory.GetFiles(Path.Combine(dir, name, "out"), "*.cs").Select(File.ReadAllText));
      //NOTE: both branches of BHL_FRONT
      string[] Defined(string gen) => Regex.Matches(gen, @"DefineOnce(?:<.+>)?\(types\.ns, ""(\w+)""").Select(m => m.Groups[1].Value)
        .OrderBy(n => n, StringComparer.Ordinal).ToArray();

      Assert.That(Defined(Out("pkg")), Is.EqualTo(new[] { "List_int32", "List_int32", "Map_string_int32", "Map_string_int32" }));
      Assert.That(Defined(Out("mid")), Is.EqualTo(new[] { "List_string", "List_string" }));
      Assert.That(Defined(Out("top")), Is.EqualTo(new[] { "List_float", "List_float" }));

      Assert.That(Out("pkg"), Does.Contain("public static NativeListTypeSymbol<int> t_List_int32;"));
      Assert.That(Out("top"), Does.Contain("global::Pkg.Bind.pkg_Bindings.t_List_int32"), "the one of an included by the included");
      Assert.That(Out("top"), Does.Contain("global::Pkg.Bind.pkg_Bindings.t_Map_string_int32"));
      Assert.That(Out("top"), Does.Contain("global::Mid.Bind.mid_Bindings.t_List_string"));
      Assert.That(Out("top"), Does.Contain(" top_Bindings.t_List_float"), "its own as before");
    }
    finally
    {
      if(Directory.Exists(dir))
        Directory.Delete(dir, true);
    }
  }

  //NOTE: an output compiled with BHL_FRONT (a host without Unity) has the declarations only
  [Test]
  public void DeclaredOnlyNativeThrowsWithItsName()
  {
    var decls = @"
using UnityBHL;
namespace T.Decls
{
[BhlClass(""geo.Hero"", typeof(T.Src.Hero))]
interface Hero
{
  [BhlCtor] void New(int hp);
  void Hit(int dmg);
  [BhlStatic] int Total();
}
}
";
    var src = @"
using UnityBHL;
namespace T.Src
{
class Hero
{
  public Hero(int hp) {}
  public void Hit(int dmg) {}
  public static int Total() => 0;
}
static class Script
{
  [BhlBind(""geo.Refresh"")] public static void Refresh() {}
}
}
";
    var gen = Generate(decls, src);
    foreach(var name in new[] { "geo.Refresh", "geo.Hero", "geo.Hero.Hit", "geo.Hero.Total" })
      Assert.That(gen, Does.Match(@"#else\s+\(exec, args_info\) => throw new System\.NotImplementedException\(""Native '" + Regex.Escape(name) + @"' has no implementation \(BHL_FRONT\)""\)\s+#endif"), gen);
  }

  static string GenerateScript(string methods)
  {
    return Generate("namespace T.Decls {}", @"
using UnityBHL;
namespace T.Src
{
class Window {}
static class Script
{
" + methods + @"
}
}
");
  }

  [Test]
  public void TypeParamMakesTheFunctionGeneric()
  {
    var gen = GenerateScript(@"
  [BhlBind] [return: BhlType(""T"")] public static Window Find([BhlTypeParam] bhl.IType type, int layer = 1) => null;
  [BhlBind] [return: BhlType(""T"")] public static async BhlTask<Window> Await(string name, [BhlTypeParam] bhl.IType type) => null;
  [BhlBind] public static void Swap([BhlTypeParam(""A"")] bhl.IType a, [BhlTypeParam(""B"")] bhl.IType b) {}
  [BhlBind] public static Window ByType(bhl.IType type) => null;
  [BhlBind] [return: BhlType(""T"")] public static Window Native([BhlTypeParam] System.Type native) => null;
");
    Assert.That(gen, Does.Contain(@"""Find"", new TypeParamType[] { T }, FuncAttrib.None, types.T(T), 1,"));
    Assert.That(gen, Does.Contain(@"""Await"", new TypeParamType[] { T }, FuncAttrib.Coro, types.T(T), 0,"));
    Assert.That(gen, Does.Contain(@"""Swap"", new TypeParamType[] { A, B }, FuncAttrib.None, types.T(""void""), 0,"));
    Assert.That(gen, Does.Contain(@"var B = new TypeParamType(""B"", 1);"));
    Assert.That(gen, Does.Contain("__b = type_args[1].Get();"));
    Assert.That(gen, Does.Contain("Script.Find(__type, __layer)"));
    Assert.That(gen, Does.Contain("Script.Await(__name, __type)"));
    Assert.That(gen, Does.Contain("System.Type __native = default;"));
    Assert.That(gen, Does.Contain("__native = global::UnityBHL.BindConv.ToNativeType(type_args[0].Get());"));
    Assert.That(Regex.Matches(gen, @"SetTypeArg\(ref dv, type_args\[0\]\.Get\(\)\)").Count, Is.EqualTo(3));
    //the only one with the type as an argument
    Assert.That(Regex.Matches(gen, @"new FuncArgSymbol\(""type""").Count, Is.EqualTo(1));
  }

  [TestCase("[BhlBind] public static void F([BhlTypeParam] int type) {}", "is expected on a bhl.IType or System.Type parameter")]
  [TestCase("[BhlBind] public static void F([BhlTypeParam] bhl.IType type = null) {}", "without a default")]
  [TestCase("[BhlBind] public static void F([BhlTypeParam] bhl.IType a, [BhlTypeParam] bhl.IType b) {}", "'T' is declared twice")]
  [TestCase("[BhlBind] [return: BhlType(\"T\")] public static int F([BhlTypeParam] bhl.IType type) => 0;", "a class or a Val is expected")]
  public void TypeParamErrors(string method, string error)
  {
    Assert.That(Assert.Throws<GenException>(() => GenerateScript(method)).Message, Does.Contain(error));
  }

  const string DialSrc = @"
namespace T.Src
{
struct Dial
{
  public float r { get; set; }
  public float area { get { return r * r; } set { r = value; } }
}
}
";

  //NOTE: [BhlStored] says which properties the value is, so a stored one bound under another name gets
  //      into the layout - the guess always skips a [BhlNative] one - and a computed one stays out
  [Test]
  public void StoredIsTheLayoutAndMayBeARenamedMember()
  {
    var src = @"
using UnityBHL;
namespace T.Decls
{
[BhlClass(typeof(T.Src.Dial), ValueType = ValueTypeEncoding.Auto)]
interface Dial
{
  [BhlStored]
  [BhlNative(""r"")]
  float radius { get; set; }

  float area { get; set; }
}
}
";
    var gen = Generate(src, DialSrc);
    Assert.That(gen, Does.Contain("dv.num = (double)v.r;"), "the marked property is the layout, under its native name");
    Assert.That(gen, Does.Not.Contain("v.area"), "the computed one is bound, but it isn't the value: " + gen);
    Assert.That(gen, Does.Not.Contain("_num2"), "a one property layout takes one slot");
    Assert.That(gen, Does.Not.Contain("ValHolder"), "it is kept in the Val, not beside it");
  }

  //NOTE: 'module' of the config: the bindings go to a native module of their own, a script imports it by the name;
  //      registered as a straight-line call, which is all the BHL front reads of the output
  [Test]
  public void ModuleOfTheConfigIsWhereTheBindingsAreDefined()
  {
    var src = @"
using UnityBHL;
namespace T.Decls
{
[BhlClass(""geo.Dial"", typeof(T.Src.Dial), ValueType = ValueTypeEncoding.Auto)]
interface Dial
{
  float r { get; set; }
}
}
";
    var gen = Generate(src, DialSrc, ", \"module\" : \":geo\"");
    Assert.That(gen, Does.Contain("types.RegisterModule(new ModuleDeclared(\":geo\", \"\"));"), "the module is registered: " + gen);
    Assert.That(gen, Does.Contain("types.FindRegisteredModule(\":geo\").ns.Nest(\"geo\").Define(cl);"), "the class is defined in it");
    Assert.That(gen, Does.Not.Contain("types.ns.Nest(\"geo\")"), "and not in the global namespace");

    var global = Generate(src, DialSrc);
    Assert.That(global, Does.Contain("types.ns.Nest(\"geo\").Define(cl);"), "without 'module' it is global as before");
    Assert.That(global, Does.Not.Contain("RegisterModule"));
  }

  //NOTE: marking nothing is what every declaration written before [BhlStored] does - it keeps being guessed
  [Test]
  public void AnUnmarkedClassIsStillGuessed()
  {
    var src = @"
using UnityBHL;
namespace T.Decls
{
[BhlClass(typeof(T.Src.Dial), ValueType = ValueTypeEncoding.Auto)]
interface Dial
{
  float area { get; set; }
}
}
";
    var gen = Generate(src, DialSrc);
    Assert.That(gen, Does.Contain("dv.num = (double)v.area;"), "guessed from the { get; set; } properties");
    Assert.That(gen, Does.Not.Contain("ValHolder"), "and it fits in the Val");
  }

  //NOTE: the point of marking. Auto answers 'can this be kept in the Val' by falling back to a pooled
  //      holder, which would quietly encode something the declaration says outright is wrong
  [Test]
  public void AMarkedLayoutWhichCantBeKeptInTheValIsAnError()
  {
    var src = @"
using UnityBHL;
namespace T.Decls
{
[BhlClass(typeof(T.Src.Dial), ValueType = ValueTypeEncoding.Auto)]
interface Dial
{
  [BhlStored]
  T.Src.Dial self { get; set; }
}
}
";
    var e = Assert.Throws<GenException>(() => Generate(src, DialSrc));
    Assert.That(e.Message, Does.Contain("bool, numbers and enums"), e.Message);
  }

  //NOTE: and without a mark the same declaration is a fallback, not an error - nothing was claimed
  [Test]
  public void AnUnmarkedLayoutWhichCantBeKeptInTheValFallsBackToPooled()
  {
    var src = @"
using UnityBHL;
namespace T.Decls
{
[BhlClass(typeof(T.Src.Dial), ValueType = ValueTypeEncoding.Auto)]
interface Dial
{
  T.Src.Dial self { get; set; }
}
}
";
    Assert.That(Generate(src, DialSrc), Does.Contain("ValHolder"));
  }

  //NOTE: Inline doesn't guess. Auto reads the same declaration, finds a layout in it and keeps it in
  //      the Val - which is the guess Inline refuses to make rather than a layout it would disagree with
  [Test]
  public void InlineNeedsItsLayoutMarked()
  {
    const string body = @"
using UnityBHL;
namespace T.Decls
{
[BhlClass(typeof(T.Src.Dial), ValueType = ValueTypeEncoding.{0})]
interface Dial
{
  float area { get; set; }
}
}
";
    Assert.That(Generate(body.Replace("{0}", "Auto"), DialSrc), Does.Contain("dv.num = (double)v.area;"),
      "Auto guesses the layout from the { get; set; } properties");

    var e = Assert.Throws<GenException>(() => Generate(body.Replace("{0}", "Inline"), DialSrc));
    Assert.That(e.Message, Does.Contain("[BhlStored]"), e.Message);
  }

  //NOTE: marked, Inline is what Auto would have picked anyway - the same codec, nothing beside the Val
  [Test]
  public void InlineGeneratesTheCodecAutoWould()
  {
    const string body = @"
using UnityBHL;
namespace T.Decls
{
[BhlClass(typeof(T.Src.Dial), ValueType = ValueTypeEncoding.{0})]
interface Dial
{
  [BhlStored]
  float area { get; set; }
}
}
";
    var inline = Generate(body.Replace("{0}", "Inline"), DialSrc);
    Assert.That(inline, Does.Contain("dv.num = (double)v.area;"));
    Assert.That(inline, Does.Not.Contain("ValHolder"));
    Assert.That(inline, Is.EqualTo(Generate(body.Replace("{0}", "Auto"), DialSrc)), "Auto picks what Inline demands");
  }

  //NOTE: and where the two really differ: a layout which can't be kept in the Val. Auto has somewhere
  //      to put it and takes it; Inline was asked for the Val itself, so there is nothing to do but say so
  [Test]
  public void InlineRefusesWhatAutoQuietlyPools()
  {
    const string body = @"
using UnityBHL;
namespace T.Decls
{
[BhlClass(typeof(T.Src.Dial), ValueType = ValueTypeEncoding.{0})]
interface Dial
{
  {1}
  T.Src.Dial self { get; set; }
}
}
";
    Assert.That(Generate(body.Replace("{0}", "Auto").Replace("{1}", ""), DialSrc), Does.Contain("ValHolder"),
      "unmarked, Auto settles for a holder");

    var e = Assert.Throws<GenException>(() => Generate(body.Replace("{0}", "Inline").Replace("{1}", "[BhlStored]"), DialSrc));
    Assert.That(e.Message, Does.Contain("bool, numbers and enums"), e.Message);
  }

  //NOTE: the Types_X helper is what hand written C# calls to make a Val of a native value and read
  //      one back. A Pooled value lives in a holder inside Val.obj, so a helper reaching for
  //      Val.NewObj/(T)v.obj builds a Val the generated accessors can't read - they go through the
  //      holder and throw InvalidCastException. Same for native_object_getter, which would otherwise
  //      hand out the holder instead of the value
  [Test]
  public void APooledTypesHelperGoesThroughItsHolder()
  {
    var src = @"
using UnityBHL;
namespace T.Decls
{
[BhlClass(typeof(T.Src.Dial), New = true, ValueType = ValueTypeEncoding.Pooled)]
interface Dial
{
  T.Src.Dial self { get; set; }
}
}
";
    var gen = Generate(src, DialSrc);
    Assert.That(gen, Does.Contain("ToVal(T.Src.Dial v) => ValHolder<T.Src.Dial>.NewVal(Value, v)"), gen);
    Assert.That(gen, Does.Contain("FromVal(Val v) => ValHolder<T.Src.Dial>.Ref(v)"));
    Assert.That(gen, Does.Contain("native_object_getter: (v) => ValHolder<T.Src.Dial>.Ref(v)"));
    Assert.That(gen, Does.Not.Contain("ToVal(T.Src.Dial o) => Val.NewObj"), "the plain object form");
  }

  //NOTE: a call is a value computed from the storage, it isn't somewhere a Val can be decoded back into
  [Test]
  public void AMarkedCallIsAnError()
  {
    var src = @"
using UnityBHL;
namespace T.Decls
{
[BhlClass(typeof(T.Src.Dial), ValueType = ValueTypeEncoding.Auto)]
interface Dial
{
  [BhlStored]
  [BhlNative(""Area()"")]
  float area { get; set; }
}
}
";
    var e = Assert.Throws<GenException>(() => Generate(src, DialSrc));
    Assert.That(e.Message, Does.Contain("a call rather than the storage"), e.Message);
  }

  //NOTE: both parsers read the attribute, in each of the shapes Syntax/Wide.cs spells it
  [Test]
  public void BothParsersReadStored()
  {
    var src = @"
using UnityBHL;
namespace T.Decls
{
[BhlClass(typeof(T.Src.Dial))]
interface Dial
{
  [BhlStored] float a { get; set; }
  [BhlStored, BhlNative(""r"")] float b { get; set; }
  float c { get; set; }
}
}
";
    foreach(var parser in new ICsParser[] { new HandParser(new List<string>()), new RoslynParser(new List<string>()) })
    {
      var decls = new CsDecls();
      parser.ParseDecls("decls.cs", src, decls);
      var fields = decls.Classes[0].Fields;
      var who = parser.GetType().Name;
      Assert.That(fields.Select(f => f.Stored), Is.EqualTo(new[] { true, true, false }), who);
      Assert.That(fields[1].Native, Is.EqualTo("r"), who + ": [BhlStored] doesn't eat the [BhlNative] beside it");
    }
  }

  //NOTE: which encodings have their codec written for them, and which bring their own
  [TestCase("ValueType = ValueTypeEncoding.Auto", true)]
  [TestCase("ValueType = ValueTypeEncoding.Inline", true)]
  [TestCase("ValueType = ValueTypeEncoding.Custom", false)]
  public void GeneratedCodecIsAskedForTheSameWays(string attr_args, bool expected)
  {
    var src = @"
using UnityBHL;
namespace Fx
{
[BhlClass(typeof(Fx.Thing), " + attr_args + @")]
interface Thing
{
  float X { get; set; }
}
}
";
    var decls = new CsDecls();
    new HandParser(new List<string>()).ParseDecls("decls.cs", src, decls);
    Assert.That(decls.Classes[0].GeneratedCodec(), Is.EqualTo(expected), attr_args);
  }


  //NOTE: end to end: a [BhlEnum] carrier plus the enum in the sources becomes a registration whose
  //      numbers come from the C# itself, so there is no second list to keep in step
  [Test]
  public void AnEnumIsRegisteredWithTheValuesTheSourcesGive()
  {
    var decls = @"
using UnityBHL;
namespace T.Decls
{
[BhlEnum(typeof(T.Src.Kind))]
[BhlEnum(""Feel"", typeof(T.Src.Haptic))]
interface Enums {}
}
";
    var src = @"
namespace T.Src
{
enum Kind { None, First = 3, Second }
enum Haptic : byte { Soft = 1 << 0, Hard = 1 << 2 }
}
";
    var gen = Generate(decls, src);
    Assert.That(gen, Does.Contain("new EnumSymbolNative"), gen);
    //NOTE: named after the native enum, or after the name the attribute gives
    Assert.That(gen, Does.Contain("\"Kind\""));
    Assert.That(gen, Does.Contain("\"Feel\""));
    Assert.That(gen, Does.Not.Contain("\"Haptic\""), "the given name replaces the native one");
    //NOTE: implicit, explicit and shifted values alike, as numbers the front end reader can take
    Assert.That(gen, Does.Contain("CheckEnumValue(en, \"Kind\", \"None\", 0)"));
    Assert.That(gen, Does.Contain("CheckEnumValue(en, \"Kind\", \"First\", 3)"));
    Assert.That(gen, Does.Contain("CheckEnumValue(en, \"Kind\", \"Second\", 4)"));
    Assert.That(gen, Does.Contain("CheckEnumValue(en, \"Feel\", \"Soft\", 1)"));
    Assert.That(gen, Does.Contain("CheckEnumValue(en, \"Feel\", \"Hard\", 4)"));
    //NOTE: typeof only where the native code is, the front end doesn't have it
    Assert.That(gen, Does.Contain("typeof(T.Src.Kind)"));
  }

  //NOTE: naming a type which isn't an enum of the sources is a mistake worth saying out loud -
  //      the alternative is a registration with no values at all
  [Test]
  public void BindingSomethingWhichIsNotAnEnumIsAnError()
  {
    var decls = @"
using UnityBHL;
namespace T.Decls
{
[BhlEnum(typeof(T.Src.Dial))]
interface Enums {}
}
";
    var e = Assert.Throws<GenException>(() => Generate(decls, DialSrc));
    Assert.That(e.Message, Does.Contain("isn't an enum of the sources"), e.Message);
  }


  //NOTE: a member named in the attribute is looked up by its type's short name, so two types of
  //      that name both having it would mean one quietly taking the other's place. Two such types
  //      with different members are fine, and common - a game and its m3 package both have a
  //      'Script' - so only the member which really is in both is refused
  [Test]
  public void AMemberOnTwoTypesOfOneNameIsRefused()
  {
    var src = @"
namespace T.A { class Thing { public int Shared; public int OnlyA; } }
namespace T.B { class Thing { public int Shared; public int OnlyB; } }
";
    string Decl(string member) => @"
using UnityBHL;
namespace T.Decls
{
[BhlClass(typeof(T.A.Thing), nameof(T.A.Thing." + member + @"))]
interface Thing {}
}
";
    var e = Assert.Throws<GenException>(() => Generate(Decl("Shared"), src));
    Assert.That(e.Message, Does.Contain("Thing.Shared"), e.Message);
    Assert.That(e.Message, Does.Contain("T.A"), e.Message);
    Assert.That(e.Message, Does.Contain("T.B"), e.Message);

    //NOTE: on one of them only, so nothing can be taken for anything else
    Assert.DoesNotThrow(() => Generate(Decl("OnlyA"), src), "a member only one of them has");
  }

  //NOTE: two enums of the same short name is ordinary in a Unity project - drm's sources have 151
  //      such names. Picking one would mean the wrong numbers in the output, so it says so, and a
  //      typeof with enough namespace on it settles which was meant
  [Test]
  public void AnAmbiguousEnumNameIsAnErrorUntilTheTypeofSaysWhich()
  {
    var src = @"
namespace T.One { enum State { Idle = 1 } }
namespace T.Two { enum State { Idle = 7 } }
";
    var ambiguous = @"
using UnityBHL;
namespace T.Decls
{
[BhlEnum(typeof(State))]
interface Enums {}
}
";
    var e = Assert.Throws<GenException>(() => Generate(ambiguous, src));
    Assert.That(e.Message, Does.Contain("is ambiguous"), e.Message);
    Assert.That(e.Message, Does.Contain("T.One.State"), e.Message);
    Assert.That(e.Message, Does.Contain("T.Two.State"), e.Message);

    var qualified = ambiguous.Replace("typeof(State)", "typeof(T.Two.State)");
    var gen = Generate(qualified, src);
    Assert.That(gen, Does.Contain("CheckEnumValue(en, \"State\", \"Idle\", 7)"), "the one the typeof names");
    Assert.That(gen, Does.Not.Contain("\"Idle\", 1"), "not the other one");

    //NOTE: a plain name carries no namespace, so the file's usings settle it - as they would for
    //      the C# compiler reading the very same typeof
    var imported = ambiguous.Replace("using UnityBHL;", "using UnityBHL;\nusing T.Two;");
    var by_using = Generate(imported, src);
    Assert.That(by_using, Does.Contain("CheckEnumValue(en, \"State\", \"Idle\", 7)"), "the one the using imports");
    Assert.That(by_using, Does.Not.Contain("\"Idle\", 1"));
  }

  //NOTE: the values are what the generated registration carries, so a parser working them out
  //      differently is a binding which disagrees with the C# enum. Both read them here, and the
  //      shapes C# allows - no value, explicit, hex, a shift, a member before this one - are all in
  [Test]
  public void BothParsersReadEnumValues()
  {
    var src = @"
namespace Fx
{
enum Plain { A, B, C }

enum Explicit : byte { X = 2, Y = 5, Z }

[System.Flags]
enum Mask { None = 0, A = 1 << 0, B = 1 << 1, C = 0x4, AB = A | B }
}
";
    foreach(var parser in new ICsParser[] { new HandParser(new List<string>()), new RoslynParser(new List<string>()) })
    {
      var decls = new CsDecls();
      parser.ParseSource("src.cs", src, new HashSet<string>(), decls);
      var who = parser.GetType().Name;

      Assert.That(decls.EnumSources.First(x => x.Name == "Plain").Values.Select(v => v.Value), Is.EqualTo(new[] { 0, 1, 2 }), who + " Plain");
      //NOTE: Z has no value of its own, so it's Y plus 1
      Assert.That(decls.EnumSources.First(x => x.Name == "Explicit").Values.Select(v => v.Value), Is.EqualTo(new[] { 2, 5, 6 }), who + " Explicit");
      Assert.That(decls.EnumSources.First(x => x.Name == "Mask").Values.Select(v => v.Value), Is.EqualTo(new[] { 0, 1, 2, 4, 3 }), who + " Mask");
      Assert.That(decls.EnumSources.First(x => x.Name == "Mask").Values.Select(v => v.Name),
        Is.EqualTo(new[] { "None", "A", "B", "C", "AB" }), who + " Mask names");
    }
  }

  //NOTE: the generated code carries the number, so a value which can't be worked out has to be said
  //      out loud rather than guessed at
  [Test]
  public void AnEnumValueWhichIsNotAConstantIsAnError()
  {
    var src = "namespace Fx { enum Odd { A = SomeClass.Member } }";
    var e = Assert.Throws<GenException>(() =>
      new HandParser(new List<string>()).ParseSource("src.cs", src, new HashSet<string>(), new CsDecls()));
    Assert.That(e.Message, Does.Contain("isn't a member before it"), e.Message);
  }

  const string HeroSrc = @"
namespace T.Src
{
class Hero
{
  public Hero() {}
  public Hero(string name, int hp) {}
}
struct Pod { public int A { get; set; } public Pod(int a) { A = a; } }
}
";

  //NOTE: bhl runs the creator and then the constructor, so with [BhlCtor]s the creator only makes the slot and
  //      each constructor makes the object - New = true becomes the one without arguments rather than a
  //      creator constructing an object the constructor would then throw away
  [Test]
  public void CtorsMakeTheObjectAndTheCreatorOnlyTheSlot()
  {
    var decls = @"
using UnityBHL;
namespace T.Decls
{
[BhlClass(typeof(T.Src.Hero), New = true)]
interface Hero
{
  [BhlCtor] void New(string name, int hp);
  [BhlCtor] static T.Src.Hero Copy(T.Src.Hero other) => other;
}

[BhlClass(typeof(T.Src.Pod), ValueType = ValueTypeEncoding.Pooled)]
interface Pod
{
  int A { get; set; }
  [BhlCtor] void New(int a);
}
}
";
    var gen = Generate(decls, HeroSrc);
    Assert.That(gen, Does.Contain("var o = default(T.Src.Hero);"), gen);
    Assert.That(gen, Does.Contain("creator: ctor_Hero"));
    Assert.That(gen, Does.Contain("var o = new T.Src.Hero(__name, __hp);"));
    Assert.That(gen, Does.Contain("v.SetObjNoRefc(o, v.type);"));
    //NOTE: the body makes the object, and its parameter of the native type is an argument
    Assert.That(gen, Does.Contain("var o = global::T.Decls.Hero.Copy(__other);"));
    //NOTE: New = true
    Assert.That(gen, Does.Contain("var o = new T.Src.Hero();"));
    Assert.That(Regex.Matches(gen, @"cl\.DefineCtor\(").Count, Is.EqualTo(4));
    //NOTE: a Pooled one goes into the holder the creator made, and needs no New for a creator
    Assert.That(gen, Does.Contain("creator: ctor_Pod"));
    Assert.That(gen, Does.Contain("ValHolder<T.Src.Pod>.MutableRef(ref v) = o;"));
  }

  //NOTE: a class without [BhlCtor] is generated as it always was, so it needs no newer bhl
  [Test]
  public void AClassWithoutCtorsIsCreatedAsBefore()
  {
    var gen = Generate("using UnityBHL;\nnamespace T.Decls { [BhlClass(typeof(T.Src.Hero), New = true)] interface Hero {} }", HeroSrc);
    Assert.That(gen, Does.Contain("var o = new T.Src.Hero();"), gen);
    Assert.That(gen, Does.Not.Contain("DefineCtor"));
  }

  [TestCase("", "[BhlCtor] void New(int hp = 3);", "can't have a default, declare an overload")]
  [TestCase("", "[BhlCtor] int New(int hp);", "it's declared void")]
  [TestCase("", "[BhlCtor] static int Make(int hp) => hp;", "it's expected to return T.Src.Hero")]
  [TestCase("", "[BhlCtor] [BhlStatic] void New(int hp);", "can't be an operator or have [BhlNative] or [BhlStatic]")]
  [TestCase("", "[BhlCtor] void A(float x); [BhlCtor] void B(double x);", "two constructors of the same BHL arguments")]
  [TestCase(", New = true", "[BhlCtor] void New();", "New = true is the constructor without arguments already")]
  public void ACtorWhichCanNotBeOneIsAnError(string class_args, string members, string error)
  {
    var decls = "using UnityBHL;\nnamespace T.Decls { [BhlClass(typeof(T.Src.Hero)" + class_args + ")] interface Hero { " + members + " } }";
    var e = Assert.Throws<GenException>(() => Generate(decls, HeroSrc));
    Assert.That(e.Message, Does.Contain(error), e.Message);
  }

  //NOTE: end to end: a [BhlAttr] struct becomes the declaration scripts compile against and the
  //      reader the host gets the same struct back from
  [Test]
  public void AnAttrIsDeclaredAndReadBackIntoItsStruct()
  {
    var decls = @"
using UnityBHL;
namespace T.Decls
{
[BhlAttr] struct export {}

[BhlAttr(""ui.range"")]
struct Range
{
  public float min, max;
  public T.Src.Kind kind;
  public string hint;
  public bool strict;
  public long big;
}
}
";
    var gen = Generate(decls, "namespace T.Src { enum Kind { A, B } }");
    Assert.That(gen, Does.Contain("\"export\"));"), gen);
    //NOTE: the given name puts it in a BHL namespace, the arguments are the fields in their order
    Assert.That(gen, Does.Contain(
      "\"range\", types.T(\"float\"), types.T(\"float\"), types.T(\"Kind\"), types.T(\"string\"), types.T(\"bool\"), types.T(\"int\")));"));
    Assert.That(gen, Does.Contain("types.ns.Nest(\"ui\").Define(new AttrSymbol("));

    Assert.That(gen, Does.Contain("TryGetAttr(this Symbol s, out global::T.Decls.export a)"));
    Assert.That(gen, Does.Contain("TryGetAttr(this Symbol s, out global::T.Decls.Range a)"));
    //NOTE: found by the full BHL name, which is how bhl stores it on the symbol
    Assert.That(gen, Does.Contain("FindAttr(s, \"ui.range\", out var args)"));
    Assert.That(gen, Does.Contain("a.max = (float)args[1].num;"));
    Assert.That(gen, Does.Contain("EnumArg(args[2], out a.kind);"));
    Assert.That(gen, Does.Contain("a.hint = args[3].str;"));
    Assert.That(gen, Does.Contain("a.strict = args[4].num != 0;"));
    Assert.That(gen, Does.Contain("a.big = (long)args[5].num;"));
  }

  //NOTE: an argument is a constant in BHL, so a field of a class could never be written by a script;
  //      and a field the generated reader can't assign is said here, not by the C# compiler later
  [TestCase("public T.Src.Dial dial;", "an argument is a bool, a number, a string or an enum")]
  [TestCase("float min;", "expected public or internal and not readonly")]
  [TestCase("public readonly float min;", "expected public or internal and not readonly")]
  public void AnAttrFieldWhichCanNotBeAnArgumentIsAnError(string field, string error)
  {
    var decls = "using UnityBHL;\nnamespace T.Decls { [BhlAttr] struct Odd { " + field + " } }";
    var e = Assert.Throws<GenException>(() => Generate(decls, DialSrc));
    Assert.That(e.Message, Does.Contain(error), e.Message);
  }

  [Test]
  public void AnAttrDeclaredTwiceIsAnError()
  {
    var decls = "using UnityBHL;\nnamespace T.Decls { [BhlAttr] struct tag {} [BhlAttr(\"tag\")] struct Other {} }";
    var e = Assert.Throws<GenException>(() => Generate(decls, ""));
    Assert.That(e.Message, Does.Contain("attribute 'tag' is declared twice"), e.Message);
  }

  //NOTE: the fixtures are worth checking against only if they're actually parsed into something
  [Test]
  public void FixturesCoverSomething()
  {
    var defines = LoadFixtureConfig("unused").Last().defines;
    var summary = Run(new HandParser(defines));
    var funcs = int.Parse(summary.Split(' ')[1]);
    var classes = int.Parse(summary.Split("funcs, ")[1].Split(' ')[0]);
    Assert.That(funcs, Is.GreaterThan(5), "funcs in the fixtures: " + summary);
    Assert.That(classes, Is.GreaterThan(3), "classes in the fixtures: " + summary);
  }

  static IEnumerable<string> SyntaxFiles =>
    Directory.GetFiles(Path.Combine(Path.GetDirectoryName(FixturesDir), "Syntax"), "*.cs");

  //NOTE: straight to the parsers, no generator: the file may hold what the generator rejects, the two only
  //      have to build the same model of it (or fail the same way - an error is dumped as the model too)
  [TestCaseSource(nameof(SyntaxFiles))]
  public void HandParserMatchesRoslynOnSyntax(string file)
  {
    var src = File.ReadAllText(file);
    var bound = new HashSet<string> { "Thing", "Other", "Third", "IThing", "Unit" };
    foreach(var defines in new[] { new List<string> { "FIXTURE_DEFINE" }, new List<string>(),
      new List<string> { "FIXTURE_DEFINE", "NESTED_DEFINE" } })
    {
      var both = new BothParser(new HandParser(defines), new RoslynParser(defines));
      AssertSameModel(() => both.ParseDecls(file, src, new CsDecls()), defines);
      AssertSameModel(() => both.ParseSource(file, src, bound, new CsDecls()), defines);
    }
  }

  //NOTE: keeps the test above honest. BothParser dumps an error as the model, so if the hand parser rejected
  //      the whole file the two would only be compared as identical error strings - agreeing on nothing
  [TestCaseSource(nameof(SyntaxFiles))]
  public void SyntaxFixtureParsesIntoAModel(string file)
  {
    var defines = new List<string> { "FIXTURE_DEFINE" };
    var decls = new CsDecls();
    Assert.DoesNotThrow(() => new HandParser(defines).ParseDecls(file, File.ReadAllText(file), decls));
    Assert.That(decls.Binds.Count + decls.BindAlls.Count + decls.Classes.Count + decls.Coroutines.Count,
      Is.GreaterThan(3), "the syntax fixture parses into nothing: " + file);
  }

  //NOTE: only a difference between the parsers fails. The two rejecting the same thing the same way is an
  //      agreement as well (BothParser dumps an error as the model), and it rethrows the hand parser's own
  //      exception after the comparison - which is what a file of shapes the generator rejects is full of
  static void AssertSameModel(Action parse, List<string> defines)
  {
    try
    {
      parse();
    }
    catch(GenException e)
    {
      if(e.Message.Contains("differs from Roslyn"))
        Assert.Fail($"defines [{string.Join(",", defines)}]: {e.Message}");
    }
  }

  //NOTE: one generation at a time per config: the editor and the console tool write the same result_dirs,
  //      and a run deletes the generated files which aren't in its own set (BindGenLock)
  [Test]
  public void OneGenerationAtATimePerConfig()
  {
    var defines = LoadFixtureConfig("unused").Last().defines;
    var key = Path.Combine(FixturesDir, "bhl_bindgen.json");

    using(var held = BindGenLock.TryAcquire(key, 0))
    {
      Assert.That(held, Is.Not.Null, "the lock is free to begin with");
      Assert.That(BindGenLock.TryAcquire(key, 0), Is.Null, "a second one doesn't get it");
      Assert.Throws<BindGenBusyException>(() => Run(new HandParser(defines)), "a run doesn't start");

      //NOTE: another config is another lock
      var other = BindGenLock.TryAcquire(key + ".other", 0);
      Assert.That(other, Is.Not.Null, "a different config doesn't contend");
      other.Dispose();
    }

    //NOTE: released - and it stays usable, the lock file isn't left locked
    Assert.DoesNotThrow(() => Run(new HandParser(defines)), "the lock is free again");
  }

  //NOTE: both parsers read the same #if: a define of the config takes the branch, the other one is skipped
  [Test]
  public void DefinesAreHonoured()
  {
    var defines = LoadFixtureConfig("unused").Last().defines;
    var summary = Run(new BothParser(new HandParser(defines), new RoslynParser(defines)));
    Assert.That(summary, Does.Contain("funcs"), summary);

    //NOTE: without the define the other branch is taken, and the parsers have to agree there too
    var none = new List<string>();
    Assert.DoesNotThrow(() => Run(new BothParser(new HandParser(none), new RoslynParser(none))));
  }
}
