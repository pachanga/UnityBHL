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

  //NOTE: an explicit ValueType is what makes a class a value type - never null, so the type checker
  //      refuses 'x == null' on it. The legacy Pod keeps its old nullable self, which is the whole
  //      point of leaving it alone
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

      Assert.That(marked, Is.EquivalentTo(new[] { "Coord", "Spot" }),
        "marked: " + string.Join(",", marked) + " plain: " + string.Join(",", plain));
      Assert.That(plain, Does.Contain("Bag"), "a class which isn't a value type stays nullable");
      Assert.That(plain, Does.Contain("Pod"), "the legacy 'Pod = true' keeps behaving as it did");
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
  //      - "in Val", "pooled", "raw box", "is a value type"
  [TestCase("ValueType = ValueTypeEncoding.Auto",   true,  false, false, true)]
  [TestCase("ValueType = ValueTypeEncoding.Custom", true,  false, false, true)]
  [TestCase("ValueType = ValueTypeEncoding.Pooled", false, true,  false, true)]
  [TestCase("ValueType = UnityBHL.ValueTypeEncoding.Pooled", false, true, false, true)]
  [TestCase("Pod = true",                           false, false, true,  false)]
  [TestCase("CustomRW = true",                      true,  false, false, false)]
  [TestCase("CustomRW = true, AutoCodec = true",    true,  false, false, false)]
  [TestCase("AutoCodec = true, CustomRW = true",    true,  false, false, false)]
  [TestCase("",                                     false, false, false, false)]
  public void EachSpellingMeansWhatItMeant(string attr_args, bool in_val, bool pooled, bool raw_box, bool is_value_type)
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
      Assert.That(c.RawBox(), Is.EqualTo(raw_box), who + " RawBox");
      Assert.That(c.IsValueType(), Is.EqualTo(is_value_type), who + " IsValueType");
    }
  }

  //NOTE: AutoCodec only generates a codec alongside CustomRW, as it always did
  [TestCase("CustomRW = true, AutoCodec = true", true)]
  [TestCase("CustomRW = true", false)]
  [TestCase("ValueType = ValueTypeEncoding.Auto", true)]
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
