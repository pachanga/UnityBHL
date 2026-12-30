using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

internal class Generator
{
  //NOTE: the config and the ones it includes, the included ones first: one model, an output per config
  readonly List<Config> confs;
  readonly ICsParser parser;
  readonly CsDecls decls = new CsDecls();
  //NOTE: with the declarations file binding it, the output is split by them
  readonly List<(MethodDecl m, string decl_file)> funcs = new List<(MethodDecl, string)>();
  //NOTE: the config of a source file, the first one listing it (an included one before the including one)
  readonly Dictionary<string, Config> owners = new Dictionary<string, Config>();
  readonly Dictionary<Config, List<string>> imports = new Dictionary<Config, List<string>>();
  //NOTE: the BHL names of the native types as a config sees them: a native type may be named by classes of several
  //      configs (as meta allowed), a config uses its own one, else the one of the nearest config it includes
  class Names
  {
    //NOTE: named otherwise: by a [BhlClass], or BHL's own (bhl.IType is Type); a type not listed is named as in C#
    public readonly Dictionary<string, string> type_names = new Dictionary<string, string> { ["IType"] = "Type" };
    //NOTE: by the qualified native type, with the config naming it; a short name of native types of different
    //      namespaces is ambiguous, such a type is qualified where it's used
    public readonly Dictionary<string, (string name, Config conf)> full_type_names = new Dictionary<string, (string, Config)>();
    public readonly HashSet<string> ambiguous_names = new HashSet<string>();
  }
  readonly Dictionary<Config, Names> names = new Dictionary<Config, Names>();
  //NOTE: custom_rw: of all the configs
  readonly HashSet<string> custom_rw = new HashSet<string>();
  //NOTE: the native types of the Pooled classes - their args, returns and fields go through
  //      ValHolder<T>, so they can't be read as a plain (T)val.obj
  readonly HashSet<string> pooled = new HashSet<string>();
  //NOTE: the layouts of the AutoCodec classes, a property per Val number
  readonly Dictionary<ClassDecl, List<FieldDecl>> codecs = new Dictionary<ClassDecl, List<FieldDecl>>();
  static readonly string[] codec_slots = { "num", "_num2", "_num3", "_num4" };
  static readonly HashSet<string> codec_keywords = new HashSet<string> { "bool", "byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong", "float", "double" };
  //NOTE: the config being emitted, its register class holds the native list and map types of its output, but the ones
  //      a config it includes defines
  Config cur;
  readonly Dictionary<Config, HashSet<string>> defined_proxies = new Dictionary<Config, HashSet<string>>();
  //NOTE: the sources with declarations ([BhlClass], [BhlInterface], [BhlCoroutine] classes, [BhlBind(typeof(T), ..)])
  readonly List<string> decl_files = new List<string>();
  //NOTE: all the sources, a type bound elsewhere (meta) must be declared in them, see Declared
  List<(string file, string src)> sources;
  readonly Dictionary<string, bool> declared = new Dictionary<string, bool>();

  static readonly System.Text.RegularExpressions.Regex decl_attrs = new System.Text.RegularExpressions.Regex(@"BhlClass|BhlInterface|BhlEnum|BhlAttr|BhlCoroutine|BhlBind\s*\(\s*typeof");

  static bool IsDeclFile(string src) => decl_attrs.IsMatch(src);

  static readonly string[] header_usings = { "System", "System.Collections", "System.Collections.Generic", "bhl" };

  //NOTE: a BHL name may be in a namespace, 'LM3.Chip': the symbol is the last part defined in the namespaces of the
  //      rest (Nest), a C# identifier made of it has '_' for '.' as metagen_bhl_bind names them (Types_LM3_Chip)
  static readonly System.Text.RegularExpressions.Regex bhl_name = new System.Text.RegularExpressions.Regex(@"^[A-Za-z_]\w*(\.[A-Za-z_]\w*)*$");

  static string Id(string name) => name.Replace('.', '_');

  static string ShortName(string name) => name.Substring(name.LastIndexOf('.') + 1);

  //NOTE: where the symbols of the config being emitted are defined: the global namespace, or the one of its module
  //      (found by its name each time: the BHL front reads the output as straight-line calls, without locals to pass)
  string NsRoot => string.IsNullOrEmpty(cur.module) ? "types.ns" : $"types.FindRegisteredModule(\"{cur.module}\").ns";

  static string NsScope(string root, string name)
  {
    var parts = name.Split('.');
    return root + string.Concat(parts.Take(parts.Length - 1).Select(p => $".Nest(\"{p}\")"));
  }

  static void CheckName(string name, SrcPos pos)
  {
    if(!bhl_name.IsMatch(name))
      throw new GenException(pos, $"'{name}' isn't a BHL name, identifiers separated by '.'");
  }

  //NOTE: the binary operators BHL may overload, the same in C#
  static readonly string[] bin_ops = { "+", "-", "*", "/", "%", "==", "!=", "<", ">", "<=", ">=" };


  //NOTE: the max of functions and classes in one output file, as metagen_bhl_bind slices its output:
  //      IL2CPP has troubles with too large files and methods
  const int SliceSize = 20;
  //NOTE: holds the ToVal/FromVal extensions. One per config, so two configs in one assembly don't
  //      collide - they generate into namespaces of their own
  const string ValConvClass = "BhlValConv";
  //NOTE: holds the TryGetAttr extensions, one per config as ValConvClass is
  const string AttrsClass = "BhlAttrs";
  //NOTE: its name and the '//dep:' lines of its header are read outside the generator too: BindGenDeps and
  //      bindgen_last_output() of bin~/bindgen.inc.php
  public const string MainFile = "register.cs";
  public const string EntryFile = "entry.cs";
  public const string Header = "//THIS FILE IS GENERATED by UnityBHL bindgen, do not edit";
  //NOTE: not Header: a generator older than the entry (one a Unity editor still has loaded while the project
  //      doesn't compile without the entry) would delete the file as a stale one of its own
  public const string EntryHeader = "//THIS FILE IS GENERATED by UnityBHL bindgen (entry_class), do not edit";

  public Generator(List<Config> confs, ICsParser parser)
  {
    this.confs = confs;
    this.parser = parser;
    foreach(var conf in confs)
    {
      if(confs.Any(c => c != conf && c.result_dir == conf.result_dir))
        throw new GenException($"{conf.FilePath}: 'result_dir' is another config's too");
      custom_rw.UnionWith(conf.custom_rw);
      imports[conf] = new List<string>();
    }
  }

  //NOTE: generates and writes the output of each config, returns the summary and whether a file was written
  //      or deleted. Throws BindGenBusyException when another bindgen holds the lock of this config for
  //      longer than lock_wait_ms (see BindGenLock): the whole run is under it, the sweep of the stale
  //      files included
  public (string summary, bool changed) Run(int lock_wait_ms = 0)
  {
    //NOTE: the config itself (the last one) keys the lock - the ones it includes are generated by this run
    var key = confs[confs.Count - 1].FilePath;
    using(var gate = BindGenLock.TryAcquire(key, lock_wait_ms))
    {
      if(gate == null)
        throw new BindGenBusyException($"another bindgen is generating for {key}");
      return Generate();
    }
  }

  (string summary, bool changed) Generate()
  {
    Collect();
    var summary = new List<string>();
    bool changed = false;
    foreach(var conf in confs)
    {
      cur = conf;
      var files = Emit(out int funcs_count, out int classes_count);

      Directory.CreateDirectory(conf.result_dir);
      int written = files.Count(kv => WriteIfChanged(Path.Combine(conf.result_dir, kv.Key), kv.Value));
      //NOTE: only the generated files, recognized by the header, anything else in the dir is left as is
      int deleted = 0;
      foreach(var file in Directory.GetFiles(conf.result_dir, "*.cs"))
      {
        if(files.ContainsKey(Path.GetFileName(file)))
          continue;
        var first = File.ReadLines(file).FirstOrDefault();
        if(first != Header && first != EntryHeader)
          continue;
        File.Delete(file);
        ++deleted;
      }
      summary.Add($"bindgen: {funcs_count} funcs, {classes_count} classes -> {conf.result_dir} ({files.Count} files, {written} written, {deleted} deleted)");
      changed |= written + deleted > 0;
    }
    return (string.Join("\n", summary), changed);
  }

  //NOTE: an unchanged output isn't touched, so neither Unity nor the BHL compiler rebuild anything
  static bool WriteIfChanged(string path, string content)
  {
    if(File.Exists(path) && File.ReadAllText(path) == content)
      return false;
    File.WriteAllText(path, content);
    return true;
  }

  void Collect()
  {
    //NOTE: the declarations are in the sources too, in the files with the attributes making them
    foreach(var conf in confs)
    {
      foreach(var file in conf.SourceFiles.Where(f => !owners.ContainsKey(f)))
        owners.Add(file, conf);
    }
    sources = owners.Keys.Select(f => (file: f, src: File.ReadAllText(f))).ToList();
    foreach(var (file, src) in sources.Where(s => IsDeclFile(s.src)))
    {
      decl_files.Add(file);
      parser.ParseDecls(file, src, decls);
    }

    ApplyDeclsNamespaces();

    //NOTE: a class names its native type in BHL, for its config and the ones including it
    foreach(var conf in confs)
      names[conf] = CollectNames(conf);

    var types = new HashSet<string>(decls.Binds.Select(b => b.Type).Concat(decls.BindAlls.Select(b => b.Type)));
    //NOTE: an AutoCodec one's native fields are checked against its layout when the type is in the sources
    foreach(var c in decls.Classes.Where(c => c.GeneratedCodec()))
      types.Add(c.NativeType.Name);
    foreach(var c in decls.Classes.Where(c => c.MemberRefs.Count > 0))
    {
      types.Add(c.NativeType.Name);
      types.UnionWith(c.MemberRefs.Where(r => r.Type != null).Select(r => r.Type));
    }
    foreach(var (file, src) in sources)
    {
      //NOTE: parsing only the files which may declare enums, bound types or [BhlBind] methods
      if(!src.Contains("enum ") && !src.Contains("BhlBind") && !types.Any(t => src.Contains("class " + t) || src.Contains("struct " + t) || src.Contains("interface " + t)))
        continue;
      parser.ParseSource(file, src, types, decls);
    }

    foreach(var all in decls.BindAlls)
      decls.Binds.AddRange(BindAll(all));

    //NOTE: by the BHL name, a method may be bound by [BhlBind] on it and in a declarations file
    var seen = new Dictionary<string, SrcPos>();
    foreach(var b in decls.Binds)
    {
      //NOTE: one of a declarations file is in the BHL namespace of its C# one (decls_namespace)
      var decl_ns = b.BhlName == null ? BhlNs(b.Pos.File, b.DeclNs) : null;
      var bhl_name = b.BhlName ?? (decl_ns != null ? decl_ns + "." + b.Name : b.Name);
      CheckName(bhl_name, b.Pos);
      if(seen.TryGetValue(bhl_name, out var other))
        throw new GenException(b.Pos, $"'{bhl_name}' is bound twice, also at {other}");
      seen.Add(bhl_name, b.Pos);
      CheckOneOwner(b.Type, b.Name, b.Pos, "[BhlBind]");
      if(!decls.Methods.TryGetValue((b.Type, b.Name), out var found) || !found[0].IsStatic)
        throw new GenException(b.Pos, $"static method '{b.Type}.{b.Name}' is not found in the sources");
      if(found.Count > 1)
        throw new GenException(found[1].Pos, $"'{b.Type}.{b.Name}' is overloaded, BHL has no overloads");
      if(found[0].IsGeneric)
        throw new GenException(found[0].Pos, $"'{b.Type}.{b.Name}' is generic, it can't be bound");
      AddFunc(bhl_name == found[0].Name ? found[0] : found[0].WithBhlName(bhl_name), b.Pos.File);
    }

    foreach(var c in decls.Coroutines)
    {
      //NOTE: the generated part of a [BhlCoroutine] class is in the namespace of the output
      if(c.DeclNs != owners[c.Pos.File].@namespace)
        throw new GenException(c.Pos, $"[BhlCoroutine] class '{c.CoroClass}' is expected in namespace '{owners[c.Pos.File].@namespace}'");
      var bhl_name = c.BhlName ?? c.Name;
      if(seen.TryGetValue(bhl_name, out var other))
        throw new GenException(c.Pos, $"'{bhl_name}' is bound twice, also at {other}");
      seen.Add(bhl_name, c.Pos);
      AddFunc(c, c.Pos.File);
    }

    var seen_attrs = new HashSet<string>();
    foreach(var a in decls.AttrDecls)
    {
      //NOTE: as a class: one named by its declaration is in the BHL namespace of its C# one
      var ns = a.NameGiven ? null : BhlNs(a.Pos.File, a.Ns);
      if(ns != null)
        a.Name = ns + "." + a.Name;
      CheckName(a.Name, a.Pos);
      if(!seen_attrs.Add(a.Name))
        throw new GenException(a.Pos, $"attribute '{a.Name}' is declared twice");
      //NOTE: said here rather than by the C# compiler about a generated file nobody wrote
      foreach(var f in a.Fields.Where(f => !f.Get || !f.Set))
        throw new GenException(f.Pos, $"attribute '{a.Name}': field '{f.Name}' is an argument, it's expected public or internal and not readonly");
    }

    ResolveBases();

    var seen_classes = new HashSet<string>();
    foreach(var c in decls.Classes)
    {
      CheckName(c.Name, c.Pos);
      if(!seen_classes.Add(c.Name))
        throw new GenException(c.Pos, $"class '{c.Name}' is bound twice");
      //NOTE: Auto picks the cheapest representation which fits: the Val's own numbers when the
      //      layout allows it, else a pooled holder beside it. Neither allocates on a write and
      //      neither is ever null, so the choice isn't observable from a script - only Inline,
      //      Custom and Pooled, which say exactly what they want, are taken as written. Inline is
      //      the same layout question asked as a demand: it has no fall back, so CheckAutoCodec
      //      runs for it below as a GeneratedCodec and whatever it refuses is reported
      if(c.ValueType == ValueTypeEncoding.Auto)
        c.ValueType = TryAutoCodec(c, out var auto_layout) ? ValueTypeEncoding.Auto : ValueTypeEncoding.Pooled;
      //NOTE: its args and returns are marshalled by Encode/Decode too, as the custom_rw of the config
      if(c.InVal())
        custom_rw.Add(c.NativeType.Name);
      if(c.Pooled())
        pooled.Add(c.NativeType.Name);
      if(c.GeneratedCodec())
        codecs[c] = CheckAutoCodec(c);
      if(c.IsInterface && (c.Parent != null || c.New || c.ValueType != ValueTypeEncoding.None || c.Fields.Count > 0 || c.MemberRefs.Count > 0 || c.Implements.Count > 0))
        throw new GenException(c.Pos, $"interface '{c.Name}' has only methods and Inherits");
      if(!c.IsInterface && c.Inherits.Count > 0)
        throw new GenException(c.Pos, $"class '{c.Name}' implements interfaces by Implements, Inherits is an interface's");
      //NOTE: as BHL calls an interface method on the object, whichever class it is
      foreach(var m in c.Methods.Where(m => c.IsInterface && (m.IsStatic || m.HasBody)))
        throw new GenException(m.Pos, $"interface method '{c.Name}.{m.Name}' can't be static or have a body");
      foreach(var m in c.Methods.Where(m => c.IsInterface && m.IsCtor))
        throw new GenException(m.Pos, $"interface '{c.Name}' can't have a constructor, a class has them");
      //NOTE: BHL's own rule: once a class has a constructor, 'new X' needs the one without arguments. New = true
      //      promised exactly that, so it stays true by becoming that constructor
      if(c.New && c.Methods.Any(m => m.IsCtor))
      {
        foreach(var m in c.Methods.Where(m => m.IsCtor && m.Params.All(p => IsVm(p.Type))))
          throw new GenException(m.Pos, $"class '{c.Name}': New = true is the constructor without arguments already");
        c.Methods.Add(new MethodDecl { Name = "New", IsCtor = true, ReturnType = new TypeDecl { Text = "void", Keyword = "void", Pos = c.Pos }, Usings = c.Usings, Pos = c.Pos });
      }
      AddImports(owners[c.Pos.File], c.Usings);
      foreach(var r in c.MemberRefs)
        AddMember(c, r);
      foreach(var m in c.Methods)
      {
        if(m.IsCtor)
        {
          if(m.Op != null || m.Native != null || m.IsStatic)
            throw new GenException(m.Pos, "a [BhlCtor] can't be an operator or have [BhlNative] or [BhlStatic]");
          //NOTE: DefineCtor of bhl has no way to say how many of the arguments are optional, and a constructor may
          //      be overloaded, which is how the same thing is said
          foreach(var p in m.Params.Where(p => p.Default != null))
            throw new GenException(p.Pos, $"a constructor's parameter can't have a default, declare an overload without '{p.Name}'");
          //NOTE: the first parameter of the native type isn't self here, as it is of a method: it's a copy constructor
          if(m.HasBody)
          {
            if(m.ReturnType.Name != c.NativeType.Name)
              throw new GenException(m.ReturnType.Pos, $"a [BhlCtor] with a body makes the object, it's expected to return {c.NativeType.Text}");
            m.Target = "global::" + (c.Ns != null ? c.Ns + "." : "") + c.DeclName;
          }
          else if(m.ReturnType.Keyword != "void")
            throw new GenException(m.ReturnType.Pos, "a [BhlCtor] without a body is the native constructor of its arguments, it's declared void");
          continue;
        }
        //NOTE: a static method with a body of the declaration itself: of the native type first a method on it (self),
        //      else a static one
        if(m.HasBody)
        {
          if(m.Op != null || m.Native != null)
            throw new GenException(m.Pos, "a method with a body can't be an operator or have [BhlNative]");
          m.Target = "global::" + (c.Ns != null ? c.Ns + "." : "") + c.DeclName;
          if(!m.IsStatic && m.Params.Count > 0 && m.Params[0].Type.Name == c.NativeType.Name)
          {
            m.Params = m.Params.Skip(1).ToList();
            m.SelfArgType = c.DeclName;
          }
          else
            m.IsStatic = true;
          continue;
        }
        //NOTE: as BHL wants an operator overload: static, of two arguments, returning a value
        if(m.Op != null && !bin_ops.Contains(m.Op))
          throw new GenException(m.Pos, $"operator '{m.Op}' is not one of {string.Join(" ", bin_ops)}");
        if(m.Op != null && (m.Params.Count != 2 || IsVm(m.Params[0].Type) || m.ReturnType.Keyword == "void" || TaskResult(m.ReturnType) != null))
          throw new GenException(m.Pos, $"operator '{m.Op}' is expected to take two arguments and return a value");
        if(m.SelfArgType == null)
          continue;
        //NOTE: as metagen_bhl_bind binds a method without its own native prefix
        var name = Id(c.Name) + "_" + m.Name;
        if(!decls.Methods.TryGetValue((m.SelfArgType, name), out var found) || !found[0].IsStatic)
          throw new GenException(m.Pos, $"static method '{m.SelfArgType}.{name}' is not found in the sources");
        m.Target = found[0].Target;
        AddImports(owners[c.Pos.File], found[0].Usings);
      }
    }
  }

  //NOTE: the C# bases of a declaration are declarations too: of a class the parent class and the implemented
  //      interfaces, of an interface the inherited ones; the types declared elsewhere are named by Parent,
  //      Implements, Inherits
  void ResolveBases()
  {
    var by_decl = decls.Classes.GroupBy(c => c.DeclName).ToDictionary(g => g.Key, g => g.ToList());
    foreach(var c in decls.Classes)
    {
      foreach(var b in c.Bases)
      {
        var base_decl = FindBase(by_decl, c, b);
        if(base_decl == null)
          throw new GenException(c.Pos, $"base '{b}' of '{c.DeclName}' isn't a [BhlClass] or [BhlInterface] declaration, a type declared elsewhere is named by Parent, Implements or Inherits");
        if(c.IsInterface && !base_decl.IsInterface)
          throw new GenException(c.Pos, $"interface '{c.Name}' can't inherit class '{base_decl.Name}'");
        if(c.IsInterface)
          c.Inherits.Add(base_decl.Name);
        else if(base_decl.IsInterface)
          c.Implements.Add(base_decl.Name);
        else if(c.Parent != null)
          throw new GenException(c.Pos, $"class '{c.Name}' has one parent, '{c.Parent}' and '{base_decl.Name}' are given");
        else
          c.Parent = base_decl.Name;
      }
    }
  }

  //NOTE: the declaration a base names, of the same name in several namespaces the one C# finds: of the namespace of
  //      the declaration or the closest enclosing one
  static ClassDecl FindBase(Dictionary<string, List<ClassDecl>> by_decl, ClassDecl c, string b)
  {
    if(!by_decl.TryGetValue(b, out var list))
      return null;
    if(list.Count == 1)
      return list[0];
    for(var ns = c.Ns; ; ns = ns.Contains('.') ? ns.Substring(0, ns.LastIndexOf('.')) : null)
    {
      var found = list.Where(d => d.Ns == ns).ToList();
      if(found.Count == 1)
        return found[0];
      if(ns == null)
        throw new GenException(c.Pos, $"base '{b}' of '{c.DeclName}' is ambiguous, qualify the declarations by their namespaces");
    }
  }

  //NOTE: decls_namespace of the config of the file: the BHL namespace of a declaration in a C# namespace under it
  string BhlNs(string file, string cs_ns)
  {
    var root = owners[file].decls_namespace;
    if(string.IsNullOrEmpty(root) || cs_ns == null || !cs_ns.StartsWith(root + "."))
      return null;
    return cs_ns.Substring(root.Length + 1);
  }

  //NOTE: the classes, interfaces and custom functions named by their declarations (not by an explicit name)
  //      in the BHL namespaces of their C# ones
  void ApplyDeclsNamespaces()
  {
    foreach(var c in decls.Classes.Where(c => !c.NameGiven))
    {
      var ns = BhlNs(c.Pos.File, c.Ns);
      if(ns != null)
        c.Name = ns + "." + c.Name;
    }
  }

  //NOTE: a member of the native type itself, or a static <Type>.<Class>_<Method>(self, ..) of another one
  //NOTE: the member dictionaries are keyed by the short name of the owning type, so looking one up
  //      when the sources have that name in more than one namespace would take whichever was
  //      parsed last - silently, and wrongly. Binding such a type is fine as long as nothing is
  //      looked up by name: drm binds two RewardWindows and a Chapter that way, declaring their
  //      members in the interface instead, which is also the way out of this
  void CheckOneOwner(string type, string member, SrcPos pos, string what)
  {
    if(!decls.MemberNamespaces.TryGetValue((type, member), out var ns) || ns.Count < 2)
      return;
    throw new GenException(pos,
      $"{what}: the sources have '{type}.{member}' in {ns.Count} namespaces - " +
      string.Join(", ", ns.OrderBy(n => n, System.StringComparer.Ordinal).Select(n => n.Length == 0 ? "<global>" : n)) +
      " - and a member is looked up by the short name of its type, so one would take the other's " +
      "place; declare the member in the interface instead of naming it here");
  }

  void AddMember(ClassDecl c, MemberRef r)
  {
    var native = c.NativeType.Name;
    if(r.Type == null || r.Type == native)
    {
      CheckOneOwner(native, r.Name, r.Pos, $"class '{c.Name}'");
      if(decls.Fields.TryGetValue((native, r.Name), out var field))
      {
        c.Fields.Add(field);
        AddImports(owners[c.Pos.File], field.Usings);
        return;
      }
      if(!decls.Methods.TryGetValue((native, r.Name), out var found))
        throw new GenException(r.Pos, $"member '{native}.{r.Name}' is not found in the sources");
      if(found.Count > 1)
        throw new GenException(found[1].Pos, $"'{native}.{r.Name}' is overloaded, BHL has no overloads");
      c.Methods.Add(found[0]);
      AddImports(owners[c.Pos.File], found[0].Usings);
      return;
    }

    var prefix = Id(c.Name) + "_";
    if(!r.Name.StartsWith(prefix))
      throw new GenException(r.Pos, $"'{r.Type}.{r.Name}' is expected to be named {prefix}<Method>");
    CheckOneOwner(r.Type, r.Name, r.Pos, $"class '{c.Name}'");
    if(!decls.Methods.TryGetValue((r.Type, r.Name), out var self_arg) || !self_arg[0].IsStatic)
      throw new GenException(r.Pos, $"static method '{r.Type}.{r.Name}' is not found in the sources");
    if(self_arg.Count > 1)
      throw new GenException(self_arg[1].Pos, $"'{r.Type}.{r.Name}' is overloaded, BHL has no overloads");
    var m = self_arg[0];
    if(m.Params.Count == 0 || m.Params[0].Type.Name != native)
      throw new GenException(m.Pos, $"the first parameter of '{r.Type}.{r.Name}' is expected to be {native} self");
    //NOTE: a copy, the same method may be bound by other declarations
    c.Methods.Add(new MethodDecl {
      Name = r.Name.Substring(prefix.Length),
      SelfArgType = r.Type,
      ReturnType = m.ReturnType,
      ReturnBhlType = m.ReturnBhlType,
      Params = m.Params.Skip(1).ToList(),
      Usings = m.Usings,
      Pos = m.Pos,
    });
  }

  void AddImports(Config owner, List<string> usings)
  {
    foreach(var u in usings)
    {
      if(!header_usings.Contains(u) && !imports[owner].Contains(u))
        imports[owner].Add(u);
    }
  }

  //NOTE: the static methods of the type in the order of the sources, each bound at the position of the
  //      declaration; a method which can't be bound fails the generation, Except leaves it out
  //      shortcut: a new file with methods of the type isn't a dep of the output, the editor regenerates
  //      on the next change of a dep
  List<BindDecl> BindAll(BindAllDecl all)
  {
    var statics = decls.Methods.Where(kv => kv.Key.type == all.Type && kv.Value.Any(m => m.IsStatic)).Select(kv => kv.Key.name).ToList();
    if(statics.Count == 0)
      throw new GenException(all.Pos, $"no static methods of '{all.Type}' are found in the sources");
    foreach(var e in all.Except.Where(e => !statics.Contains(e.Name)))
      throw new GenException(e.Pos, $"static method '{all.Type}.{e.Name}' is not found in the sources");
    return statics.Where(name => !all.Except.Any(e => e.Name == name))
      .Select(name => new BindDecl { Type = all.Type, Name = name, DeclNs = all.DeclNs, Pos = all.Pos }).ToList();
  }

  void AddFunc(MethodDecl m, string decl_file)
  {
    funcs.Add((m, decl_file));
    //NOTE: the signatures are written as in their files, so the output imports their usings
    AddImports(owners[decl_file], m.Usings);
  }

  enum Kind
  {
    Void,
    Builtin,
    Any,
    Enum,
    Obj,
    CustomRW,
    //NOTE: a value type held in Val.obj by a pooled ValHolder<T>, see ValueTypeEncoding.Pooled
    Pooled,
    Tuple,
    //NOTE: IList<T>, Items[0] is T
    Arr,
    //NOTE: IList, BHL []any
    AnyArr,
    //NOTE: IDictionary<string, T> of a parameter, BHL [string]T of a builtin T: copied, Items[0] is T
    Map,
    //NOTE: Action<..> or Func<..>, Items are the args
    Func,
  }

  class TypeRef
  {
    public Kind Kind;
    //NOTE: the C# type as written in the source (a keyword for builtins)
    public string Cs;
    public string Bhl;
    public List<TypeRef> Items;
    //NOTE: the name of the native list type of an Arr, named as metagen_bhl_bind does
    public string Proxy;
    //NOTE: the field holding the native list type of an Arr
    public string ProxyField;
    //NOTE: the return type of a Func
    public TypeRef Ret;
    //NOTE: a coroutine Func
    public bool IsCoro;
    //NOTE: of a [BhlTypeParam] parameter and of a result being a T: the type parameter; TypeArg: the C# expression
    //      of its actual type, only of a result; IsNativeType: the parameter is a System.Type
    public string TypeParam;
    public string TypeArg;
    public bool IsNativeType;

    //NOTE: the type of a C# variable holding the value
    public string Native => Kind == Kind.Any ? "bhl.Val" : Cs;

    public bool IsFloat => Cs == "float" || Cs == "double";
  }

  static readonly Dictionary<string, string> builtins = new Dictionary<string, string>
  {
    {"float", "float"}, {"double", "float"},
    {"int", "int"}, {"uint", "int"}, {"short", "int"}, {"ushort", "int"}, {"sbyte", "int"}, {"byte", "int"},
    {"long", "int"}, {"ulong", "int"},
    {"string", "string"}, {"bool", "bool"},
  };

  //NOTE: meta names of builtins, the native list types are named after them
  static readonly Dictionary<string, string> meta_names = new Dictionary<string, string>
  {
    {"float", "float"}, {"double", "double"},
    {"int", "int32"}, {"uint", "uint32"}, {"short", "int16"}, {"ushort", "uint16"}, {"sbyte", "int8"}, {"byte", "uint8"},
    {"long", "int64"}, {"ulong", "uint64"},
    {"string", "string"}, {"bool", "bool"},
  };

  static readonly TypeRef void_type = new TypeRef { Kind = Kind.Void, Cs = "void", Bhl = "void" };

  static readonly TypeDecl no_result = new TypeDecl();

  //NOTE: the result type of a BhlTask form: no_result for BhlTask, BhlFinallyTask, T for BhlTask<T>,
  //      BhlFinallyTask<T>, null if it's not one
  static TypeDecl TaskResult(TypeDecl t)
  {
    if(t.Name != "BhlTask" && t.Name != "BhlFinallyTask")
      return null;
    if(t.GenericArgs == null)
      return no_result;
    return t.GenericArgs.Count == 1 ? t.GenericArgs[0] : null;
  }

  //NOTE: is_field: a field may be a List<T> too, it's read as IList<T> and written by copying into the list
  //NOTE: the layout of a generated codec is the declaration's get/set properties, the native ones of the same names:
  //      the native type may be out of the sources (UnityEngine.Vector3); when it's in them, each of its non-private
  //      instance fields must be in the layout, else its value would be lost in the Val
  //NOTE: the same question CheckAutoCodec answers, without the explanation - Auto falls back to
  //      Pooled rather than refusing, so there is nothing to explain. [BhlStored] is the exception:
  //      the declaration says which properties the layout is, so getting it wrong is a mistake to
  //      report rather than something to quietly encode another way
  bool TryAutoCodec(ClassDecl c, out List<FieldDecl> layout)
  {
    layout = null;
    try
    {
      layout = CheckAutoCodec(c);
      return true;
    }
    catch(GenException)
    {
      if(c.Fields.Any(f => f.Stored))
        throw;
      return false;
    }
  }

  List<FieldDecl> CheckAutoCodec(ClassDecl c)
  {
    //NOTE: marked, the declaration says what the value is; unmarked, it's guessed - a [BhlNative] property
    //      is left out as one computed from the storage rather than kept in it (Quaternion.eulerAngles)
    var marked = c.Fields.Where(f => f.Stored).ToList();
    //NOTE: Inline is the spelling for a type whose representation is meant to be pinned down, so it doesn't
    //      guess: a guess it can't make is a fall back for Auto, but here there is nothing to fall back to
    if(c.ValueType == ValueTypeEncoding.Inline && marked.Count == 0)
      throw new GenException(c.Pos, $"class '{c.Name}': Inline keeps the [BhlStored] properties in the Val and there are none - mark them, or ask for Auto to have the layout guessed");
    var layout = marked.Count > 0 ? marked : c.Fields.Where(f => f.Get && f.Set && f.Native == null).ToList();
    if(layout.Count == 0)
      throw new GenException(c.Pos, $"class '{c.Name}': AutoCodec takes its layout from the [BhlStored] or else the {{ get; set; }} properties, there are none");
    if(layout.Count > codec_slots.Length)
      throw new GenException(layout[codec_slots.Length].Pos, $"class '{c.Name}': AutoCodec keeps at most {codec_slots.Length} properties in the Val, '{layout[codec_slots.Length].Name}' is one more");
    foreach(var f in layout)
    {
      //NOTE: the guess takes get/set ones only, a marked one is taken as it's asked for and checked here
      if(!f.Get || !f.Set)
        throw new GenException(f.Pos, $"class '{c.Name}': the [BhlStored] '{f.Name}' is expected to be a {{ get; set; }} property, the Val is decoded back into it");
      //NOTE: [BhlNative] is any C# written after the receiver, and a call is a value computed from the storage
      if(f.Native != null && f.Native.IndexOf('(') != -1)
        throw new GenException(f.Pos, $"class '{c.Name}': the [BhlStored] '{f.Name}' is read as '{f.Native}', a call rather than the storage the Val is decoded back into");
      if(!(f.Type.Keyword != null ? codec_keywords.Contains(f.Type.Keyword) : f.Type.GenericArgs == null && decls.Enums.Contains(f.Type.Name)))
        throw new GenException(f.Pos, $"class '{c.Name}': AutoCodec keeps bool, numbers and enums, '{f.Name}' is '{f.Type.Text}'");
      CheckOneOwner(c.NativeType.Name, NativeOf(f), f.Pos, $"class '{c.Name}'");
      if(decls.Fields.TryGetValue((c.NativeType.Name, NativeOf(f)), out var native) && !native.Set)
        throw new GenException(f.Pos, $"class '{c.Name}': '{c.NativeType.Name}.{NativeOf(f)}' is read only, AutoCodec can't decode it");
    }
    foreach(var kv in decls.Fields.Where(kv => kv.Key.type == c.NativeType.Name && kv.Value.IsField))
    {
      if(!layout.Any(f => NativeOf(f) == kv.Key.name))
        throw new GenException(c.Pos, $"class '{c.Name}': the field '{c.NativeType.Name}.{kv.Key.name}' isn't in the AutoCodec layout, a [BhlStored] or {{ get; set; }} property, its value would be lost");
    }
    return layout;
  }

  //NOTE: the native member the property is read and written through, its own name unless renamed
  static string NativeOf(FieldDecl f)
  {
    return f.Native ?? f.Name;
  }

  //NOTE: the values are written out as numbers rather than as the C# members, because the whole
  //      registration is read by bhl's .cs bindings reader with BHL_FRONT defined - it doesn't
  //      compile the file, so it can't resolve EnumX.Member. CheckEnumValue is what keeps the
  //      numbers honest, outside a release build
  void EmitEnum(StringBuilder sb, EnumDecl e)
  {
    var native = FullName(e.NativeType);
    var values = FindEnumValues(e);

    sb.Append("  {\n");
    sb.Append($"    var en = new EnumSymbolNative({OriginCode(e.Pos)}, \"{e.Name}\"\n");
    sb.Append("    #if !BHL_FRONT\n");
    sb.Append($"    , typeof({native})\n");
    sb.Append("    #else\n");
    sb.Append("    , null\n");
    sb.Append("    #endif\n");
    sb.Append("    );\n");
    sb.Append($"    {NsScope(NsRoot, e.Name)}.Define(en);\n");
    foreach(var v in values)
      sb.Append($"    CheckEnumValue(en, \"{e.Name}\", \"{v.Name}\", {v.Value});\n");
    sb.Append("  }\n\n");
  }

  //NOTE: BHL takes only constants as the arguments of an attribute - literals and enum values - so a
  //      field of any other type would declare an attribute no script could ever write
  void EmitAttr(StringBuilder sb, AttrDecl a)
  {
    var args = "";
    foreach(var f in a.Fields)
    {
      var t = Resolve(f.Type, false);
      if(t.Kind != Kind.Builtin && t.Kind != Kind.Enum)
        throw new GenException(f.Pos, $"attribute '{a.Name}': '{f.Name}' is a '{f.Type.Text}', an argument is a bool, a number, a string or an enum");
      args += ", " + TypeRefCode(t);
    }
    sb.Append($"  {NsScope(NsRoot, a.Name)}.Define(new AttrSymbol({OriginCode(a.Pos)}, \"{ShortName(a.Name)}\"{args}));\n\n");
  }

  //NOTE: the attribute a script put on the symbol, read back into the struct declaring it. BHL keeps
  //      every argument as a Const, a number or a string, whatever its declared type. An enum goes
  //      through EnumArg rather than a cast, so the generated code never has to name the field's type
  //      - the name as the declaration wrote it may not resolve from the namespace of the output
  void EmitAttrReader(StringBuilder sb, AttrDecl a)
  {
    sb.Append($"  static public bool TryGetAttr(this Symbol s, out global::{a.Target} a)\n  {{\n");
    sb.Append("    a = default;\n");
    sb.Append($"    if(!FindAttr(s, \"{a.Name}\", out var args))\n      return false;\n");
    for(int i = 0; i < a.Fields.Count; ++i)
    {
      var f = a.Fields[i];
      var t = Resolve(f.Type, false);
      if(t.Kind == Kind.Enum)
        sb.Append($"    EnumArg(args[{i}], out a.{f.Name});\n");
      else if(t.Cs == "string")
        sb.Append($"    a.{f.Name} = args[{i}].str;\n");
      else if(t.Cs == "bool")
        sb.Append($"    a.{f.Name} = args[{i}].num != 0;\n");
      else
        sb.Append($"    a.{f.Name} = ({t.Cs})args[{i}].num;\n");
    }
    sb.Append("    return true;\n  }\n\n");
  }

  const string AttrHelpers =
    "  static bool FindAttr(Symbol s, string name, out Const[] args)\n" +
    "  {\n" +
    "    args = null;\n" +
    "    if(s.attrs == null)\n" +
    "      return false;\n" +
    "    foreach(var a in s.attrs)\n" +
    "    {\n" +
    "      if(a.name != name)\n" +
    "        continue;\n" +
    "      args = a.args;\n" +
    "      return true;\n" +
    "    }\n" +
    "    return false;\n" +
    "  }\n\n" +
    "  static void EnumArg<T>(Const c, out T v) where T : struct, System.Enum => v = (T)System.Enum.ToObject(typeof(T), (long)c.num);\n";

  //NOTE: the sources are read, not compiled, so an enum is found by the name written in the typeof.
  //      Two of the same short name in different namespaces is ordinary in a Unity project, so the
  //      typeof is matched against each candidate's full name - qualify it and the ambiguity is
  //      gone. What is never done is picking one of them silently: the values go into the output,
  //      so the wrong enum means the wrong numbers
  List<EnumValue> FindEnumValues(EnumDecl e)
  {
    var written = e.NativeType.Text.Replace(" ", "");
    var named = decls.EnumSources.Where(s => s.Name == e.NativeType.Name).ToList();
    if(named.Count == 0)
      throw new GenException(e.Pos, $"enum '{e.Name}': '{e.NativeType.Text}' isn't an enum of the sources");

    var hits = named.Count == 1 ? named
      : named.Where(s => s.FullName == written || s.FullName.EndsWith("." + written) || written.EndsWith("." + s.FullName)).ToList();

    //NOTE: a typeof written as a plain name carries no namespace, so the file's usings are what a
    //      C# compiler would resolve it by - and so is this, rather than making the author spell
    //      out a name their own file already imports
    if(hits.Count > 1 && !written.Contains("."))
    {
      var imported = hits.Where(h => h.Ns != null && e.Usings != null && e.Usings.Contains(h.Ns)).ToList();
      if(imported.Count > 0)
        hits = imported;
    }

    if(hits.Count == 0)
      throw new GenException(e.Pos,
        $"enum '{e.Name}': '{e.NativeType.Text}' doesn't name any of {string.Join(", ", named.Select(s => s.FullName))}");
    if(hits.Count > 1)
      throw new GenException(e.Pos,
        $"enum '{e.Name}': '{e.NativeType.Text}' is ambiguous, the sources have {hits.Count} of that name - " +
        string.Join(", ", hits.Select(s => $"{s.FullName} ({s.Pos.File})")) +
        " - write the typeof with enough of its namespace to tell them apart");

    if(hits[0].Values.Count == 0)
      throw new GenException(e.Pos, $"enum '{e.Name}': '{e.NativeType.Text}' has no values");
    return hits[0].Values;
  }

  //NOTE: emitted once per file which registers an enum. The check is what catches the generated
  //      numbers and the C# enum drifting apart - by name, so another member of the same value is
  //      fine - and a release build doesn't pay for it on every start
  const string EnumHelper =
    "static void CheckEnumValue(EnumSymbolNative en, string enum_name, string val_name, int val)\n" +
    "{\n" +
    "#if !BHL_FRONT && !BHL_BIND_SKIP_ENUM_NAME_CHECK && (!UNITY_5_3_OR_NEWER || UNITY_EDITOR || DEVELOPMENT_BUILD)\n" +
    "  var native = en.GetNativeType();\n" +
    "  if(!System.Enum.IsDefined(native, val_name) ||\n" +
    "     unchecked((int)System.Convert.ToInt64(System.Enum.Parse(native, val_name))) != val)\n" +
    "    throw new System.Exception($\"Enum '{enum_name}' doesn't have '{val_name}' at {val}\");\n" +
    "#endif\n" +
    "  en.Define(new EnumItemSymbol(new Origin(), val_name, val));\n" +
    "}\n\n";

  //NOTE: as a project's hand written codec of a CustomRW type: Encode sets the type, ToVal makes a Val of it
  void EmitCodec(StringBuilder sb, ClassDecl c)
  {
    var cs = c.NativeType.Text;
    var layout = codecs[c];
    var enc = new StringBuilder();
    var dec = new StringBuilder();
    for(int i = 0; i < layout.Count; ++i)
    {
      var f = layout[i];
      var slot = "dv." + codec_slots[i];
      var kw = f.Type.Keyword;
      var member = NativeOf(f);
      if(kw == "bool")
      {
        enc.Append($"    {slot} = v.{member} ? 1 : 0;\n");
        dec.Append($"    v.{member} = {slot} != 0;\n");
      }
      else if(kw == "long" || kw == "ulong")
      {
        //NOTE: a double doesn't keep all the 64 bits of a number, its bits are kept instead
        enc.Append($"    {slot} = System.BitConverter.Int64BitsToDouble((long)v.{member});\n");
        dec.Append($"    v.{member} = ({kw})System.BitConverter.DoubleToInt64Bits({slot});\n");
      }
      else
      {
        enc.Append($"    {slot} = (double)v.{member};\n");
        dec.Append($"    v.{member} = ({f.Type.Text}){slot};\n");
      }
    }
    sb.Append($"  public static void Encode(ref this Val dv, {cs} v)\n  {{\n    dv.type = Types_{Id(c.Name)}.Value;\n{enc}  }}\n\n");
    //NOTE: no ToVal here - every bound type gets one, and its FromVal, from BhlValConv. Encode and
    //      Decode stay: they are what the generated accessors and this type's own ToVal are built on
    sb.Append($"  public static void Decode(this Val dv, ref {cs} v)\n  {{\n{dec}  }}\n");
  }

  //NOTE: the config included by the one being emitted which defines the native list or map type, null if none does.
  //      The included ones are emitted, and registered, first
  Config ProxyOwner(string proxy)
  {
    return cur.AllIncludes().FirstOrDefault(c => defined_proxies[c].Contains(proxy));
  }

  string ProxyField(string proxy)
  {
    var owner = ProxyOwner(proxy);
    return (owner == null ? cur.register_class : $"global::{owner.@namespace}.{owner.register_class}") + $".t_{proxy}";
  }

  Names CollectNames(Config conf)
  {
    var n = new Names();
    foreach(var owner in conf.AllIncludes().Prepend(conf))
    {
      foreach(var c in decls.Classes.Where(c => owners[c.Pos.File] == owner))
      {
        var cs = c.NativeType.Name;
        var full = FullName(c.NativeType);
        if(n.full_type_names.TryGetValue(full, out var same))
        {
          if(same.conf == owner && same.name != c.Name)
            throw new GenException(c.Pos, $"'{full}' is named '{same.name}' by another class, the class names it '{c.Name}'");
          //NOTE: named by a nearer config
          continue;
        }
        n.full_type_names[full] = (c.Name, owner);
        if(n.type_names.TryGetValue(cs, out var other) && other != c.Name)
        {
          if(cs == "IType" || !full.Contains("."))
            throw new GenException(c.Pos, $"'{cs}' is named '{other}' by another class or BHL itself, the class names it '{c.Name}'");
          n.ambiguous_names.Add(cs);
          continue;
        }
        n.type_names[cs] = c.Name;
      }
    }
    return n;
  }

  //NOTE: is_ret_item: an item of a returned tuple, a value C# hands to BHL like a return
  TypeRef Resolve(TypeDecl t, bool is_return, bool is_coro = false, bool is_field = false, string bhl_type = null, bool is_ret_item = false)
  {
    //NOTE: [BhlType("Name")], e.g. a C# IList as the IList class rather than []any; a custom_rw one is still kept in Val
    if(bhl_type != null)
      return new TypeRef { Kind = t.Name == null ? Kind.Obj : custom_rw.Contains(t.Name) ? Kind.CustomRW : pooled.Contains(t.Name) ? Kind.Pooled : Kind.Obj, Cs = t.Text, Bhl = bhl_type };
    if(t.Keyword != null)
    {
      if(t.Keyword == "void" && is_return)
        return new TypeRef { Kind = Kind.Void, Cs = t.Keyword, Bhl = "void" };
      if(builtins.TryGetValue(t.Keyword, out var bhl))
        return new TypeRef { Kind = Kind.Builtin, Cs = t.Keyword, Bhl = bhl };
    }
    else if(t.TupleItems != null && is_return)
    {
      return new TypeRef { Kind = Kind.Tuple, Cs = t.Text, Items = t.TupleItems.Select(i => Resolve(i, false, is_ret_item: true)).ToList() };
    }
    else if(t.Name == "IList" && t.GenericArgs == null)
    {
      return new TypeRef { Kind = Kind.AnyArr, Cs = t.Text, Bhl = "any" };
    }
    //NOTE: a returned RefcList<T> is an IList<T> too, the type tells a C# caller the list is pooled and its reference
    //      is the caller's (BHL takes it over); a parameter is IList<T>, BHL passes in a list of its own, not a RefcList
    else if(t.Name == "RefcList" && !(is_return || is_ret_item))
    {
      throw new GenException(t.Pos, $"type '{t.Text}': a RefcList<T> is for returns, a parameter or a field is IList<T>");
    }
    else if((t.Name == "IList" || t.Name == "RefcList" || (is_field && t.Name == "List")) && t.GenericArgs?.Count == 1)
    {
      var item = Resolve(t.GenericArgs[0], false);
      if(item.Kind != Kind.Any && item.Kind != Kind.Arr && item.Kind != Kind.AnyArr)
        return new TypeRef { Kind = Kind.Arr, Cs = t.Text, Items = new List<TypeRef> { item },
          Proxy = "List_" + (item.Kind == Kind.Builtin ? meta_names[item.Cs] : Id(item.Bhl)),
          ProxyField = ProxyField("List_" + (item.Kind == Kind.Builtin ? meta_names[item.Cs] : Id(item.Bhl))) };
    }
    else if((t.Name == "IDictionary" || (is_field && t.Name == "Dictionary")) && t.GenericArgs?.Count == 2)
    {
      var key = Resolve(t.GenericArgs[0], false);
      var item = Resolve(t.GenericArgs[1], false);
      if(key.Cs != "string" || item.Kind != Kind.Builtin)
        throw new GenException(t.Pos, $"type '{t.Text}': an IDictionary<string, T> of a builtin T is supported");
      var map_name = "Map_string_" + meta_names[item.Cs];
      return new TypeRef { Kind = Kind.Map, Cs = t.Text, Bhl = $"[string]{item.Bhl}", Items = new List<TypeRef> { item },
        Proxy = map_name, ProxyField = ProxyField(map_name) };
    }
    else if(t.Name == "Action" || (t.Name == "Func" && t.GenericArgs != null))
    {
      var sig = (t.GenericArgs ?? new List<TypeDecl>()).Select(a => Resolve(a, false)).ToList();
      var ret = void_type;
      if(t.Name == "Func")
      {
        ret = sig[sig.Count - 1];
        sig.RemoveAt(sig.Count - 1);
      }
      return new TypeRef { Kind = Kind.Func, Cs = "VM.FuncPtr", Items = sig, Ret = ret, IsCoro = is_coro };
    }
    else if(t.Name != null && t.GenericArgs == null)
    {
      var kind = t.Name == "Val" ? Kind.Any : custom_rw.Contains(t.Name) ? Kind.CustomRW : pooled.Contains(t.Name) ? Kind.Pooled : decls.Enums.Contains(t.Name) ? Kind.Enum : Kind.Obj;
      var n = names[cur];
      string bhl_name;
      if(n.full_type_names.TryGetValue(FullName(t), out var named))
        bhl_name = named.name;
      else
      {
        if(n.ambiguous_names.Contains(t.Name))
          throw new GenException(t.Pos, $"type '{t.Text}' is ambiguous, native types of different namespaces are named '{t.Name}': qualify it");
        if(kind == Kind.Obj && !n.type_names.ContainsKey(t.Name) && !Declared(t.Name))
          throw new GenException(t.Pos, $"type '{t.Text}' is declared neither by a [BhlClass] nor in the sources: a generated one not generated yet, or a missing source dir?");
        bhl_name = n.type_names.TryGetValue(t.Name, out var short_name) ? short_name : t.Name;
      }
      return new TypeRef { Kind = kind, Cs = t.Text, Bhl = kind == Kind.Any ? "any" : bhl_name };
    }
    throw new GenException(t.Pos, $"type '{t.Text}' is not supported");
  }

  static string FullName(TypeDecl t)
  {
    return t.Text.StartsWith("global::") ? t.Text.Substring(8) : t.Text;
  }

  //NOTE: a type which isn't a [BhlClass] (bound elsewhere, e.g. by meta) is declared in the sources: a missing one, e.g.
  //      an enum of a generated source not generated yet, would be bound as a class silently. The text is searched
  //      rather than parsed, the sources are parsed only when they may have bindings
  bool Declared(string name)
  {
    if(!declared.TryGetValue(name, out var found))
    {
      var re = new System.Text.RegularExpressions.Regex($@"\b(class|struct|interface|record)\s+{name}\b");
      found = sources.Any(s => s.src.Contains(name) && re.IsMatch(s.src));
      declared[name] = found;
    }
    return found;
  }

  static string TypeRefCode(TypeRef t)
  {
    if(t.TypeParam != null)
      return $"types.T({t.TypeParam})";
    if(t.Kind == Kind.Tuple)
      return "types.TTuple(" + string.Join(",", t.Items.Select(TypeRefCode)) + ")";
    if(t.Kind == Kind.Arr)
      return "types.TArr(" + TypeRefCode(t.Items[0]) + ")";
    if(t.Kind == Kind.AnyArr)
      return "types.TArr(types.T(\"any\"))";
    if(t.Kind == Kind.Map)
      return "types.TMap(types.T(\"string\"), " + TypeRefCode(t.Items[0]) + ")";
    if(t.Kind == Kind.Func)
      return $"types.TFunc({(t.IsCoro ? "true" : "false")}, {TypeRefCode(t.Ret)}" + string.Concat(t.Items.Select(i => ", " + TypeRefCode(i))) + ")";
    return $"types.T(\"{t.Bhl}\")";
  }

  const string Conv = "global::UnityBHL.BindConv.";

  //NOTE: the native value by a BindConv rule, op is "To" (src is a Val) or "Pop" (src is the exec);
  //      null for a plain value, read from a field of the Val by the generated code itself
  static string ConvExpr(TypeRef t, string op, string src)
  {
    switch(t.Kind)
    {
      case Kind.Any:
        return $"{Conv}{op}Any({src})";
      case Kind.Arr:
        return $"{Conv}{op}List<{t.Items[0].Cs}>({src}, {t.ProxyField})";
      case Kind.AnyArr:
        return $"{Conv}{op}AnyList({src})";
      case Kind.Map:
        return $"{Conv}{op}Dict<{t.Items[0].Cs}>({src}, static dv => {Val2NativeExpr(t.Items[0], "dv")})";
      case Kind.Func:
        return $"{Conv}{op}Func({src})";
      default:
        return null;
    }
  }

  //NOTE: the native value of a Val, null for a custom_rw type, it's read by its Decode(..)
  static string Val2NativeExpr(TypeRef t, string val)
  {
    switch(t.Kind)
    {
      case Kind.Builtin:
        switch(t.Cs)
        {
          case "double": return $"{val}.num";
          case "string": return $"{val}.str";
          case "bool": return $"{val}.bval";
          default: return $"({t.Cs}){val}.num";
        }
      case Kind.Enum:
        return $"({t.Cs})((int){val}.num)";
      case Kind.CustomRW:
        return null;
      //NOTE: a copy of the held struct - the holder is shared, the value is not
      case Kind.Pooled:
        return $"ValHolder<{t.Cs}>.Ref({val})";
      default:
        return ConvExpr(t, "To", val) ?? $"({t.Cs}){val}.obj";
    }
  }

  static string Val2Native(TypeRef t, string val, string native)
  {
    if(t.Kind == Kind.CustomRW)
      return $"{val}.Decode(ref {native});";
    return $"{native} = {Val2NativeExpr(t, val)};";
  }

  static string Native2Val(TypeRef t, string native, string val)
  {
    switch(t.Kind)
    {
      case Kind.Builtin:
        if(t.IsFloat)
          return $"{val}.SetFlt({native});";
        if(t.Cs == "string")
          return $"{val}.SetStr({native});";
        if(t.Cs == "bool")
          return $"{val}.SetBool({native});";
        return $"{val}.SetInt({native});";
      case Kind.Any:
      case Kind.Func:
        return $"{val}.SetObj({native}, Types.Any);";
      case Kind.Enum:
        return $"{val}.SetInt((int){native});";
      case Kind.CustomRW:
        return $"{val}.Encode({native});";
      //NOTE: a fresh holder, rented from the pool with one reference which the Val takes over
      case Kind.Pooled:
        return $"{val} = ValHolder<{t.Cs}>.NewVal(Types_{Id(t.Bhl)}.Value, {native});";
      //NOTE: a native function returning its array argument gives BHL its own array back
      case Kind.Arr:
        return $"{t.ProxyField}.SetList(ref {val}, {native});";
      //NOTE: BHL gets the dictionary itself
      case Kind.Map:
        return $"{t.ProxyField}.SetMap(ref {val}, {native});";
      default:
        return $"{val}.SetObjNoRefc({native}, Types_{Id(t.Bhl)}.Value);";
    }
  }

  //NOTE: pushes the native return value(s) onto the stack
  static void ReturnVal(StringBuilder sb, TypeRef t, string var, string indent)
  {
    if(t.TypeParam != null)
    {
      var set = t.Kind == Kind.Any ? $"var dv = {var};" : $"var dv = new Val(); {Native2Val(t, var, "dv")}";
      sb.Append($"{indent}{{ {set} {Conv}SetTypeArg(ref dv, {t.TypeArg}); exec.stack.Push(dv); }}\n");
    }
    else if(t.Kind == Kind.Tuple)
    {
      //NOTE: items are pushed from the last one
      for(int i = t.Items.Count; i-- > 0;)
        sb.Append($"{indent}{{ var dv{i} = new Val(); {Native2Val(t.Items[i], var + ".Item" + (i + 1), "dv" + i)} exec.stack.Push(dv{i}); }}\n");
    }
    else if(t.Kind == Kind.Any)
      sb.Append($"{indent}exec.stack.Push({var});\n");
    else if(t.Kind == Kind.Builtin)
    {
      if(t.IsFloat)
        sb.Append($"{indent}exec.stack.Push((double){var});\n");
      else if(t.Cs == "string" || t.Cs == "bool")
        sb.Append($"{indent}exec.stack.Push(({t.Cs}){var});\n");
      else
        sb.Append($"{indent}exec.stack.Push(Val.NewInt((double){var}));\n");
    }
    else
      sb.Append($"{indent}{{ var dv = new Val(); {Native2Val(t, var, "dv")} exec.stack.Push(dv); }}\n");
  }

  static string DisposeArg(TypeRef t, string v)
  {
    switch(t.Kind)
    {
      case Kind.Any:
        return $"{v}._refc?.Release(); {v} = default;";
      case Kind.Arr:
      case Kind.AnyArr:
        return $"{{ if({v} is IRefcounted rfc) rfc.Release(); {v} = default; }}";
      case Kind.Func:
        return $"{v}?.Release(); {v} = default;";
      default:
        return null;
    }
  }

  class Func
  {
    public MethodDecl Decl;
    public List<(string name, TypeRef type, string def)> Args;
    public TypeRef Ret;
    //NOTE: returns a BhlTask form (BitGames.BhlTask of UnityBHL), bound as a coroutine, Ret is its result
    public bool IsTask;

    public bool IsCoroutine => Decl.IsCoroutine || IsTask;
    //NOTE: a first VM parameter gets the VM running the call (exec.vm), a first VM.ExecState one the call's
    //      exec; it's not a BHL argument. Null if none
    public string PassVm;

    public string Name => Decl.BhlName ?? Decl.Name;
    public bool HasArgs => Args.Count > 0;
    //NOTE: [BhlTypeParam] ones, the rest are the arguments in BHL
    public List<(string name, TypeRef type, string def)> TypeArgs => Args.Where(a => a.type.TypeParam != null).ToList();
    public List<(string name, TypeRef type, string def)> BhlArgs => Args.Where(a => a.type.TypeParam == null).ToList();
    public bool HasDisposableArgs => Args.Any(a => DisposeArg(a.type, "") != null);
    //NOTE: a builtin or any returned by a non coroutine is pushed directly, others by the generated ReturnValue(..)
    public bool HasReturnValue => Ret.Kind != Kind.Void && (IsCoroutine || (Ret.Kind != Kind.Builtin && Ret.Kind != Kind.Any));
    public List<TypeRef> RetItems => Ret.Kind == Kind.Void ? new List<TypeRef>() : Ret.Kind == Kind.Tuple ? Ret.Items : new List<TypeRef> { Ret };
  }

  static bool IsVm(TypeDecl t)
  {
    return t.Name == "VM" && t.GenericArgs == null && (t.Text == "VM" || t.Text == "bhl.VM") || IsExec(t);
  }

  static bool IsExec(TypeDecl t)
  {
    return t.Name == "ExecState" && (t.Text == "VM.ExecState" || t.Text == "bhl.VM.ExecState");
  }

  TypeRef ResolveParam(ParamDecl p)
  {
    if(p.TypeParam != null)
    {
      if((p.Type.Name != "IType" && p.Type.Name != "Type") || p.Default != null)
        throw new GenException(p.Pos, "[BhlTypeParam] is expected on a bhl.IType or System.Type parameter without a default");
      return new TypeRef { Kind = Kind.Obj, Cs = p.Type.Text, TypeParam = p.TypeParam, IsNativeType = p.Type.Name == "Type" };
    }
    if(p.BhlTypeOf == null)
      return Resolve(p.Type, false, p.IsCoroutine, bhl_type: p.BhlType);
    var t = Resolve(p.BhlTypeOf, false, p.IsCoroutine);
    if(t.Kind != Kind.Func || p.Type.Name != "FuncPtr")
      throw new GenException(p.Pos, "[BhlType(typeof(T))] is expected on a VM.FuncPtr parameter, T a func type (Action, Func<..>)");
    return t;
  }

  Func ResolveFunc(MethodDecl m)
  {
    foreach(var p in m.Params)
    {
      if(p.Modifiers != "")
        throw new GenException(p.Pos, $"parameter modifier '{p.Modifiers}' is not supported");
    }
    if(m.IsCoroutine && m.CoroClass == null)
      throw new GenException(m.Pos, $"a coroutine is bound as a BhlTask function or a [BhlCoroutine] class, '{m.Name}' is neither");
    var task_result = TaskResult(m.ReturnType);
    //NOTE: as @bhl_pass_vm of metagen_bhl_bind, after self of a class method (not among Params)
    bool pass_vm = m.Params.Count > 0 && IsVm(m.Params[0].Type);
    if(pass_vm && m.CoroClass != null)
      throw new GenException(m.Params[0].Pos, "a [BhlCoroutine] class has exec itself, its Init can't take a VM or VM.ExecState argument");
    var type_params = m.Params.Where(p => p.TypeParam != null).ToList();
    if(type_params.Count > 0 && (m.CoroClass != null || m.IsCtor || m.Op != null))
      throw new GenException(type_params[0].Pos, "[BhlTypeParam] is not supported for a [BhlCoroutine] class, a constructor and an operator");
    if(type_params.GroupBy(p => p.TypeParam).FirstOrDefault(g => g.Count() > 1) is {} same)
      throw new GenException(same.Last().Pos, $"type parameter '{same.Key}' is declared twice");
    var ret_param = type_params.FirstOrDefault(p => p.TypeParam == m.ReturnBhlType);
    var ret_bhl_type = ret_param == null ? m.ReturnBhlType : null;
    var f = new Func {
      Decl = m,
      PassVm = !pass_vm ? null : IsExec(m.Params[0].Type) ? "exec" : "exec.vm",
      Args = m.Params.Skip(pass_vm ? 1 : 0).Select(p => (name: p.Name, type: ResolveParam(p), def: p.Default)).ToList(),
      IsTask = task_result != null,
      Ret = task_result == null ? Resolve(m.ReturnType, true, bhl_type: ret_bhl_type) : task_result == no_result ? void_type : Resolve(task_result, true, bhl_type: ret_bhl_type),
    };
    if(ret_param != null)
    {
      if(f.Ret.Kind != Kind.Obj && f.Ret.Kind != Kind.Any)
        throw new GenException(m.ReturnType.Pos, $"returning '{m.ReturnType.Text}' as '{ret_param.TypeParam}' is not supported: a class or a Val is expected");
      f.Ret.TypeParam = ret_param.TypeParam;
      f.Ret.TypeArg = $"type_args[{type_params.IndexOf(ret_param)}].Get()";
    }
    if(f.IsTask)
    {
      //NOTE: the coroutine outlives the call of the method, the args would be released while the task still uses them
      foreach(var a in f.Args.Where(a => DisposeArg(a.type, "") != null))
        throw new GenException(m.Params.First(p => p.Name == a.name).Pos, $"a BhlTask coroutine can't take '{a.type.Cs}' yet: the arg would be released before the task completes");
    }
    foreach(var p in m.Params.Where(p => p.IsCoroutine))
    {
      if(f.Args.First(a => a.name == p.Name).type.Kind != Kind.Func)
        throw new GenException(p.Pos, "[BhlCoroutine] is expected on a func-typed parameter");
    }
    if(f.RetItems.Any(i => i.Kind == Kind.AnyArr || i.Kind == Kind.Func))
      throw new GenException(m.ReturnType.Pos, $"returning '{m.ReturnType.Text}' is not supported");
    return f;
  }

  class Class
  {
    public ClassDecl Decl;
    public TypeRef Self;
    public List<(FieldDecl decl, TypeRef type)> Fields;
    public List<Func> Methods;
  }

  Class ResolveClass(ClassDecl c)
  {
    var cl = new Class {
      Decl = c,
      Self = new TypeRef { Kind = c.InVal() ? Kind.CustomRW : c.Pooled() ? Kind.Pooled : Kind.Obj, Cs = c.NativeType.Text, Bhl = c.Name },
      Fields = c.Fields.Select(f => (f, Resolve(f.Type, false, is_field: true, bhl_type: f.BhlType))).ToList(),
      Methods = c.Methods.Select(ResolveFunc).ToList(),
    };
    if(c.IsInterface && cl.Methods.FirstOrDefault(m => m.TypeArgs.Count > 0) is Func generic)
      throw new GenException(generic.Decl.Pos, "[BhlTypeParam] is not supported for a method of a BHL interface");
    foreach(var f in cl.Fields)
    {
      if(f.type.Kind == Kind.AnyArr || f.type.Kind == Kind.Func)
        throw new GenException(f.decl.Pos, $"a field of type '{f.decl.Type.Text}' is not supported");
    }
    //NOTE: by the BHL types: float and double are different constructors to C# and the same one to BHL
    var seen_ctors = new HashSet<string>();
    foreach(var m in cl.Methods.Where(m => m.Decl.IsCtor))
    {
      if(!seen_ctors.Add(string.Join(",", m.Args.Select(a => TypeRefCode(a.type)))))
        throw new GenException(m.Decl.Pos, $"class '{c.Name}' has two constructors of the same BHL arguments");
    }
    return cl;
  }

  //NOTE: a part of the output: the functions and classes of one declarations file, or a slice of them
  class Slice
  {
    public string Name;
    public List<Class> Classes = new List<Class>();
    public List<Func> Funcs = new List<Func>();
    public int Count => Classes.Count + Funcs.Count;
  }

  //NOTE: the output files by their names
  //NOTE: the output of the config being emitted (cur), the funcs and classes of its sources
  Dictionary<string, string> Emit(out int funcs_count, out int classes_count)
  {
    var resolved = funcs.Where(f => owners[f.decl_file] == cur).Select(f => (f: ResolveFunc(f.m), f.decl_file)).ToList();
    var classes = decls.Classes.Where(c => owners[c.Pos.File] == cur).Select(ResolveClass).ToList();
    var enums = decls.EnumDecls.Where(e => owners[e.Pos.File] == cur).ToList();
    var attrs = decls.AttrDecls.Where(a => owners[a.Pos.File] == cur).ToList();
    funcs_count = resolved.Count;
    classes_count = classes.Count;
    var all_funcs = resolved.Select(r => r.f).Concat(classes.SelectMany(c => c.Methods)).ToList();
    //NOTE: the native list types of the array args, returns and fields, by name in the order of use
    var proxies = new Dictionary<string, TypeRef>();
    //NOTE: the native map types (a string key), the same way
    var map_proxies = new Dictionary<string, TypeRef>();
    var arr_types = all_funcs.SelectMany(f => f.Args.Select(a => a.type).Concat(f.RetItems))
      .Concat(classes.SelectMany(c => c.Fields.Select(f => f.type)));
    foreach(var t in arr_types)
    {
      if(t.Kind == Kind.Arr && !proxies.ContainsKey(t.Proxy) && ProxyOwner(t.Proxy) == null)
        proxies.Add(t.Proxy, t.Items[0]);
      if(t.Kind == Kind.Map && !map_proxies.ContainsKey(t.Proxy) && ProxyOwner(t.Proxy) == null)
        map_proxies.Add(t.Proxy, t.Items[0]);
    }
    defined_proxies[cur] = new HashSet<string>(proxies.Keys.Concat(map_proxies.Keys));

    //NOTE: the files the output is made of, the Unity editor regenerates it when one of them changes
    var deps = decl_files.Where(f => owners[f] == cur)
      .Concat(all_funcs.Select(f => f.Decl.Pos.File))
      .Concat(classes.SelectMany(c => c.Decl.Fields.Select(f => f.Pos.File)))
      .Select(f => Path.GetRelativePath(cur.Dir, f).Replace('\\', '/'))
      .Distinct()
      .OrderBy(f => f, System.StringComparer.Ordinal);

    var slices = MakeSlices(classes, resolved, cur.Dir);
    var files = new Dictionary<string, string>();
    foreach(var slice in slices)
      files.Add(slice.Name + ".cs", EmitSlice(slice));

    var sb = new StringBuilder();
    sb.Append(Header + "\n");
    foreach(var d in deps)
      sb.Append($"//dep: {d}\n");
    EmitFileBegin(sb);
    if(proxies.Count > 0 || map_proxies.Count > 0)
    {
      sb.Append("#if !BHL_FRONT\n");
      //NOTE: public, a config including this one uses them, its output may be in another assembly
      foreach(var kv in proxies)
        sb.Append($"public static NativeListTypeSymbol<{kv.Value.Native}> t_{kv.Key};\n");
      foreach(var kv in map_proxies)
        sb.Append($"public static NativeMapTypeSymbol<string, {kv.Value.Native}> t_{kv.Key};\n");
      sb.Append("#endif\n\n");
    }

    //NOTE: as BHL_AutoBindings of metagen_bhl_bind: all RegisterBegin(..) go before all RegisterEnd(..),
    //      which set up the classes once all the types are defined
    sb.Append("public static void RegisterBegin(Types types)\n{\n");
    if(!string.IsNullOrEmpty(cur.module))
      sb.Append($"  types.RegisterModule(new ModuleDeclared(\"{cur.module}\", \"\"));\n");
    //NOTE: before the classes, a field or an argument of one may be an enum
    foreach(var e in enums)
      EmitEnum(sb, e);
    //NOTE: after the enums, an argument of one may be an enum
    foreach(var a in attrs)
      EmitAttr(sb, a);
    foreach(var kv in proxies)
      EmitProxy(sb, kv.Key, kv.Value);
    foreach(var kv in map_proxies)
      EmitMapProxy(sb, kv.Key, kv.Value);
    foreach(var slice in slices)
      sb.Append($"  Register_{slice.Name}(types);\n");
    sb.Append("}\n\n");

    if(enums.Count > 0)
      sb.Append(EnumHelper);

    sb.Append("public static void RegisterEnd(Types types)\n{\n");
    foreach(var c in classes)
    {
      sb.Append("#if !BHL_FRONT\n");
      sb.Append($"  Types_{Id(c.Decl.Name)}.Value = SetupType(types, \"{c.Decl.Name}\");\n");
      sb.Append("#else\n");
      sb.Append($"  types.SetupType(\"{c.Decl.Name}\");\n");
      sb.Append("#endif\n");
    }
    sb.Append("}\n\n");

    if(classes.Count > 0)
    {
      sb.Append("#if !BHL_FRONT\n");
      sb.Append("static IType SetupType(Types types, string name)\n{\n");
      sb.Append("  var tmp = types.T(name).Get();\n");
      sb.Append("  if(tmp == null)\n    throw new System.Exception(\"Type '\" + name + \"' not resolved\");\n");
      sb.Append("  if(tmp is ClassSymbolNative csn)\n    csn.Setup();\n");
      sb.Append("  else if(tmp is InterfaceSymbolNative isn)\n    isn.Setup();\n");
      sb.Append("  return tmp;\n}\n");
      sb.Append("#endif\n\n");
    }
    sb.Append("}\n\n");

    if(classes.Count > 0)
    {
      //NOTE: the same holders as metagen_bhl_bind declares, the code it generates refers to them
      sb.Append("#if !BHL_FRONT\n");
      //NOTE: ToVal makes the Val of a native value typed as the class, FromVal is the native value of a Val
      foreach(var c in classes)
      {
        var cs = c.Decl.NativeType.Text;
        sb.Append($"static public class Types_{Id(c.Decl.Name)} {{\n  static public IType Value;\n");
        if(c.Decl.InVal())
        {
          sb.Append($"  static public Val ToVal({cs} v) {{ var dv = new Val(); dv.Encode(v); return dv; }}\n");
          sb.Append($"  static public {cs} FromVal(Val v) {{ {cs} r = default; v.Decode(ref r); return r; }}\n");
        }
        //NOTE: a Pooled value lives in a holder in Val.obj, not as the object itself - hand written
        //      code reaching for Val.NewObj here would build a Val the generated accessors then fail
        //      to read, since they go through the holder
        else if(c.Decl.Pooled())
        {
          sb.Append($"  static public Val ToVal({cs} v) => ValHolder<{cs}>.NewVal(Value, v);\n");
          sb.Append($"  static public {cs} FromVal(Val v) => ValHolder<{cs}>.Ref(v);\n");
        }
        else
        {
          sb.Append($"  static public Val ToVal({cs} o) => Val.NewObj(o, Value);\n");
          sb.Append($"  static public {cs} FromVal(Val v) => ({cs})v.obj;\n");
        }
        sb.Append("}\n");
      }

      //NOTE: the same two conversions as extensions, so they're found from the value rather than
      //      from a type name nobody remembers: spawn.ToVal(), v.FromVal(out M3SourceSpawn spawn).
      //      That matters because the wrong way - Val.NewObj(value, Types_X.Value) - stays valid C#
      //      and only fails once an accessor reads the Val, far from whoever built it.
      //      FromVal takes an out rather than returning: a Val says nothing about which type to read
      //      it as, so the overload is picked by the variable's type, at compile time
      sb.Append($"static public class {ValConvClass}\n{{\n");
      foreach(var c in classes)
      {
        var cs = c.Decl.NativeType.Text;
        var id = Id(c.Decl.Name);
        sb.Append($"  static public Val ToVal(this {cs} v) => Types_{id}.ToVal(v);\n");
        sb.Append($"  static public void FromVal(this Val v, out {cs} o) => o = Types_{id}.FromVal(v);\n");
      }
      sb.Append("}\n");
      sb.Append("#endif\n\n");
    }
    if(attrs.Count > 0)
    {
      sb.Append("#if !BHL_FRONT\n");
      sb.Append($"static public class {AttrsClass}\n{{\n");
      foreach(var a in attrs)
        EmitAttrReader(sb, a);
      sb.Append(AttrHelpers);
      sb.Append("}\n");
      sb.Append("#endif\n\n");
    }
    var auto_codecs = classes.Where(c => c.Decl.GeneratedCodec()).ToList();
    if(auto_codecs.Count > 0)
    {
      sb.Append("#if !BHL_FRONT\n");
      sb.Append($"public static class {cur.register_class}_Codecs\n{{\n");
      for(int i = 0; i < auto_codecs.Count; ++i)
      {
        if(i > 0)
          sb.Append("\n");
        EmitCodec(sb, auto_codecs[i].Decl);
      }
      sb.Append("}\n");
      sb.Append("#endif\n\n");
    }
    sb.Append("}\n");
    files.Add(MainFile, sb.ToString());
    if(cur == confs[confs.Count - 1] && !string.IsNullOrEmpty(cur.entry_class))
      files.Add(EntryFile, EmitEntry());
    return files;
  }

  //NOTE: by declarations file in the order of the files, split into slices of SliceSize; named after the file,
  //      files of the same name (sources with [BhlBind] methods in different dirs) after their paths from conf_dir
  static List<Slice> MakeSlices(List<Class> classes, List<(Func f, string decl_file)> funcs, string conf_dir)
  {
    var by_file = new SortedDictionary<string, Slice>(System.StringComparer.Ordinal);
    Slice Of(string file)
    {
      if(!by_file.TryGetValue(file, out var s))
        by_file[file] = s = new Slice();
      return s;
    }
    foreach(var c in classes)
      Of(c.Decl.Pos.File).Classes.Add(c);
    foreach(var (f, file) in funcs)
      Of(file).Funcs.Add(f);

    string Sanitize(string s) => System.Text.RegularExpressions.Regex.Replace(s, @"\W", "_");
    var same_names = by_file.Keys.GroupBy(f => Sanitize(Path.GetFileNameWithoutExtension(f)))
      .Where(g => g.Count() > 1).SelectMany(g => g).ToHashSet();

    var slices = new List<Slice>();
    var names = new Dictionary<string, string>();
    foreach(var kv in by_file)
    {
      var name = !same_names.Contains(kv.Key) ? Sanitize(Path.GetFileNameWithoutExtension(kv.Key)) :
        Sanitize(Path.ChangeExtension(Path.GetRelativePath(conf_dir, kv.Key), null).Replace("..", "up"));
      if(names.TryGetValue(name, out var other))
        throw new GenException($"files '{other}' and '{kv.Key}' make outputs of the same name '{name}'");
      names.Add(name, kv.Key);

      var all = kv.Value;
      int count = (all.Count + SliceSize - 1) / SliceSize;
      for(int i = 0; i < count; ++i)
      {
        var slice = new Slice { Name = count == 1 ? name : $"{name}_{i}" };
        //NOTE: classes first, as in the declarations
        var units = all.Classes.Cast<object>().Concat(all.Funcs).Skip(i * SliceSize).Take(SliceSize);
        foreach(var u in units)
        {
          if(u is Class c)
            slice.Classes.Add(c);
          else
            slice.Funcs.Add((Func)u);
        }
        slices.Add(slice);
      }
    }
    return slices;
  }

  void EmitFileBegin(StringBuilder sb)
  {
    sb.Append("#pragma warning disable CS0162\n");
    sb.Append("#pragma warning disable UDR0001\n\n");
    foreach(var u in header_usings)
      sb.Append($"using {u};\n");
    sb.Append("#if !BHL_FRONT\n");
    //NOTE: the namespaces of the included outputs have the Types_<Class> of their classes
    foreach(var imp in cur.imports.Concat(imports[cur]).Concat(cur.AllIncludes().Select(i => i.@namespace)).Except(header_usings).Except(new[] { cur.@namespace }).Distinct())
      sb.Append($"using {imp};\n");
    sb.Append("#endif\n");
    sb.Append("using Types = bhl.Types;\n\n");
    sb.Append($"namespace {cur.@namespace} {{\n\n");
    sb.Append($"static public partial class {cur.register_class} {{\n\n");
  }

  //NOTE: read by the BHL compiler as well, so straight-line calls only. An included config goes before
  //      the ones including it, the order native functions are indexed in
  string EmitEntry()
  {
    var sb = new StringBuilder();
    sb.Append(EntryHeader + "\n");
    sb.Append("using bhl;\n\n");
    sb.Append($"namespace {cur.@namespace} {{\n\n");
    sb.Append($"public class {cur.entry_class} : IUserBindings\n{{\n");
    sb.Append("  public void Register(Types types)\n  {\n");
    //NOTE: the package's own bindings (":unitybhl"), hand-written in the shape of the generated ones
    sb.Append("    UnityBHL.UnityBindings.RegisterBegin(types);\n");
    foreach(var conf in confs)
      sb.Append($"    {conf.@namespace}.{conf.register_class}.RegisterBegin(types);\n");
    sb.Append("\n");
    sb.Append("    UnityBHL.UnityBindings.RegisterEnd(types);\n");
    foreach(var conf in confs)
      sb.Append($"    {conf.@namespace}.{conf.register_class}.RegisterEnd(types);\n");
    sb.Append("  }\n}\n\n}\n");
    return sb.ToString();
  }

  string EmitSlice(Slice slice)
  {
    var sb = new StringBuilder();
    sb.Append(Header + "\n");
    EmitFileBegin(sb);
    sb.Append($"public static void Register_{slice.Name}(Types types)\n{{\n");
    foreach(var c in slice.Classes)
      EmitClass(sb, c);
    foreach(var f in slice.Funcs)
      EmitFunc(sb, f, "fn_" + Id(f.Name), NsScope(NsRoot, f.Name), f.Decl.CoroClass != null ? null : $"{f.Decl.Target}.{f.Decl.Name}", null, false);
    sb.Append("}\n\n}\n\n");

    //NOTE: the generated parts of the [BhlCoroutine] classes
    var coros = slice.Funcs.Where(f => f.Decl.CoroClass != null).ToList();
    if(coros.Count > 0)
    {
      sb.Append("#if !BHL_FRONT\n\n");
      foreach(var f in coros)
        EmitPartial(sb, f);
      sb.Append("#endif\n\n");
    }
    sb.Append("}\n");
    return sb.ToString();
  }

  //NOTE: the BHL names of types as a list of ProxyType, null if none
  static string ProxyTypes(List<string> names)
  {
    return names.Count == 0 ? "null" : "new List<ProxyType>() { " + string.Join(", ", names.Select(n => $"types.T(\"{n}\")")) + " }";
  }

  void EmitClass(StringBuilder sb, Class c)
  {
    if(c.Decl.IsInterface)
    {
      EmitInterface(sb, c);
      return;
    }
    //NOTE: name as a part of C# identifiers
    var name = Id(c.Decl.Name);
    var native = c.Self.Cs;
    sb.Append("  {\n");
    var ctors = c.Methods.Where(m => m.Decl.IsCtor).ToList();
    //NOTE: bhl runs the creator and then the constructor picked by the arguments, which has the instance on the
    //      stack. A native object is made by its own constructor, arguments and all, so with [BhlCtor]s the
    //      creator only makes the slot - nothing is constructed twice and the type needs no parameterless one
    bool has_creator = c.Decl.New || ctors.Count > 0;
    if(has_creator)
    {
      sb.Append($"    static void ctor_{name}(VM.ExecState exec, ref Val v, IType type)\n    {{\n");
      sb.Append("    #if !BHL_FRONT\n");
      sb.Append($"      var o = {(ctors.Count > 0 ? $"default({native})" : $"new {native}()")};\n");
      sb.Append(
        c.Decl.InVal() ? "      v.Encode(o);\n" :
        //NOTE: SetObj, not SetObjNoRefc - a holder is refcounted, and MutableRef's copy on write
        //      is decided by that count
        c.Decl.Pooled() ? $"      v = ValHolder<{native}>.NewVal(type, o);\n" :
        "      v.SetObjNoRefc(o, type);\n");
      sb.Append("    #endif\n    }\n\n");
    }
    if(c.Decl.Pooled())
    {
      sb.Append($"    static void zero_{name}(VM.ExecState exec, ref Val v, IType type)\n    {{\n");
      sb.Append("    #if !BHL_FRONT\n");
      sb.Append($"      v = ValHolder<{native}>.NewVal(type, default({native}));\n");
      sb.Append("    #endif\n    }\n\n");
    }
    sb.Append($"    var cl = new ClassSymbolNative({OriginCode(c.Decl.Pos)}, \"{ShortName(c.Decl.Name)}\",\n");
    sb.Append(c.Decl.Parent != null ? $"      types.T(\"{c.Decl.Parent}\"),\n" : "      new ProxyType(),\n");
    sb.Append($"      proxy_implements: {ProxyTypes(c.Decl.Implements)},\n");
    sb.Append($"      creator: {(has_creator ? "ctor_" + name : "null")}\n");
    sb.Append("      #if !BHL_FRONT\n");
    sb.Append($"      , native_type: typeof({native})\n");
    if(c.Decl.InVal())
      sb.Append($"      , native_object_getter: (v) => {{ {native} tmp = default; v.Decode(ref tmp); return tmp; }}\n");
    //NOTE: a Pooled one keeps the value in a holder, so Val.obj is the holder rather than the value
    //      anyone asking for the native object wants
    else if(c.Decl.Pooled())
      sb.Append($"      , native_object_getter: (v) => ValHolder<{native}>.Ref(v)\n");
    sb.Append("      #endif\n");
    sb.Append("    );\n");
    //NOTE: an Auto or Custom one lives in the Val's own numbers, so it has no null to hold:
    //      comparing it with null, assigning null to it or reaching through it with '?.' is a
    //      compile error naming the type rather than a check which is always false. A Pooled one
    //      is a value type too: its holder is a reference in Val.obj, so it would have a null to
    //      be - default_init below is what stops that, giving a declared variable the zero instead.
    //      Unguarded, so the .cs reader sees it and the LSP and the CLI agree (needs bhl beta39)
    if(c.Decl.IsValueType())
      sb.Append("    cl.is_value_type = true;\n");
    //NOTE: a value type has no null to be, and zeroed Val slots would leave a Pooled one with no
    //      holder at all - so it says what its zero is. Not the creator: that one is what 'new X()'
    //      gives, which a binding may choose to be something else
    if(c.Decl.Pooled())
      sb.Append($"    cl.default_init = zero_{name};\n");
    sb.Append($"    {NsScope(NsRoot, c.Decl.Name)}.Define(cl);\n\n");

    foreach(var (f, t) in c.Fields)
    {
      var member = "f." + (f.Native ?? f.Name);
      sb.Append("    {\n");
      if(f.Get)
      {
        sb.Append($"      static void get_{name}_{f.Name}(VM.ExecState exec, Val ctx, ref Val v, FieldSymbol fld)\n      {{\n");
        sb.Append("      #if !BHL_FRONT\n");
        if(c.Decl.InVal())
          sb.Append($"        {native} f = default; ctx.Decode(ref f);\n");
        else if(c.Decl.Pooled())
          sb.Append($"        ref var f = ref ValHolder<{native}>.Ref(ctx);\n");
        else
          sb.Append($"        var f = ({native})ctx.obj;\n");
        //NOTE: the value a getter gives is the caller's (BHL 3.0.0-beta62): one the field keeps is retained
        //      if it's refcounted, one made here (a pooled holder) is given as it is
        if(t.Kind == Kind.Any)
          sb.Append($"        v = {member}; v._refc?.Retain();\n");
        else
        {
          sb.Append($"        {Native2Val(t, member, "v")}\n");
          //NOTE: a pooled list (RefcList<T>) kept by the field; a script's array behind a view is retained by SetList
          if(t.Kind == Kind.Arr || t.Kind == Kind.Map)
            sb.Append($"        if(v._refc != null && ReferenceEquals(v.obj, {member})) v._refc.Retain();\n");
        }
        sb.Append("      #endif\n      }\n");
      }
      if(f.Set)
      {
        sb.Append($"      static void set_{name}_{f.Name}(VM.ExecState exec, ref Val ctx, Val v, FieldSymbol fld)\n      {{\n");
        sb.Append("      #if !BHL_FRONT\n");
        if(c.Decl.InVal())
          sb.Append($"        {native} f = default; ctx.Decode(ref f);\n");
        //NOTE: writes straight through when nobody else holds the value, else into its own copy
        else if(c.Decl.Pooled())
          sb.Append($"        ref var f = ref ValHolder<{native}>.MutableRef(ref ctx);\n");
        else
          sb.Append($"        var f = ({native})ctx.obj;\n");
        //NOTE: Decode(..) needs a variable, not a property
        if(t.Kind == Kind.CustomRW)
          sb.Append($"        {{ {t.Native} tmp = default; {Val2Native(t, "v", "tmp")} {member} = tmp; }}\n");
        //NOTE: the BHL array is copied into a new native list (NativeListTypeSymbol<T>.CopyTo), the one the
        //      field had is left as it was
        else if(t.Kind == Kind.Arr || t.Kind == Kind.Map)
          sb.Append($"        {{ var tmp = {member}; {t.ProxyField}.CopyTo(v, ref tmp); {member} = tmp; }}\n");
        else
          sb.Append($"        {Val2Native(t, "v", member)}\n");
        //NOTE: a value type is changed in a copy, it's written back
        //NOTE: a Pooled one needs no write back: MutableRef wrote into the Val's own holder
        if(c.Decl.InVal())
          sb.Append("        ctx.Encode(f);\n");
        sb.Append("      #endif\n      }\n");
      }
      sb.Append($"      cl.Define(new FieldSymbol({OriginCode(f.Pos)}, \"{f.Name}\", {TypeRefCode(t)}, {(f.Get ? $"get_{name}_{f.Name}" : "null")}, {(f.Set ? $"set_{name}_{f.Name}" : "null")}));\n");
      sb.Append("    }\n");
    }

    for(int i = 0; i < ctors.Count; ++i)
      EmitCtor(sb, c, ctors[i], $"new_{name}_{i}");

    foreach(var m in c.Methods.Where(m => !m.Decl.IsCtor))
    {
      bool self_arg = m.Decl.SelfArgType != null;
      //NOTE: a static one is called on the native type, it has no self
      if(m.Decl.IsStatic)
      {
        var callee = m.Decl.HasBody ? $"{m.Decl.Target}.{m.Decl.Name}" : $"{native}.{m.Decl.Native ?? m.Decl.Name}";
        EmitFunc(sb, m, name + "_" + m.Name, "cl", callee, null, false, is_static: true, owner: c.Decl.Name);
        //NOTE: also as the operator, as @bhl_bin_op of metagen_bhl_bind binds it additionally to the method
        if(m.Decl.Op != null)
          EmitFunc(sb, m, name + "_" + m.Name + "_op", "cl", callee, null, false, is_static: true, bhl_name: m.Decl.Op, owner: c.Decl.Name);
      }
      else
        EmitFunc(sb, m, name + "_" + m.Name, "cl", m.Decl.HasBody ? $"{m.Decl.Target}.{m.Decl.Name}" : self_arg ? $"{m.Decl.Target}.{name}_{m.Name}" : "__self." + (m.Decl.Native ?? m.Name), c.Self, self_arg, owner: c.Decl.Name);
    }
    sb.Append("  }\n");
  }

  //NOTE: the arguments are popped and the object made of them is put where the creator left the slot, on the
  //      top of the stack - where bhl expects the instance to stay (needs bhl 3.0.0-beta51)
  static void EmitCtor(StringBuilder sb, Class c, Func f, string local_fn)
  {
    var native = c.Self.Cs;
    sb.Append("    {\n");
    sb.Append("      #if !BHL_FRONT\n");
    sb.Append($"      static bhl.Coroutine {local_fn}(VM.ExecState exec, FuncArgsInfo args_info)\n      {{\n");
    foreach(var a in f.Args)
      sb.Append($"        {a.type.Native} __{a.name} = default;\n");
    ReadArgs(sb, f, "__", "        ");
    var call_args = f.Args.Select(a => "__" + a.name);
    if(f.PassVm != null)
      call_args = call_args.Prepend(f.PassVm);
    sb.Append($"        var o = {(f.Decl.HasBody ? $"{f.Decl.Target}.{f.Decl.Name}" : "new " + native)}({string.Join(", ", call_args)});\n");
    sb.Append("        ref var v = ref exec.stack.Peek();\n");
    sb.Append(
      c.Decl.InVal() ? "        v.Encode(o);\n" :
      //NOTE: into the holder the creator made, a new one would leave that one never released
      c.Decl.Pooled() ? $"        ValHolder<{native}>.MutableRef(ref v) = o;\n" :
      "        v.SetObjNoRefc(o, v.type);\n");
    foreach(var a in f.Args)
    {
      var dispose = DisposeArg(a.type, "__" + a.name);
      if(dispose != null)
        sb.Append($"        {dispose}\n");
    }
    sb.Append("        return null;\n      }\n");
    sb.Append("      #endif\n\n");
    sb.Append("      cl.DefineCtor(\n");
    sb.Append("        #if !BHL_FRONT\n");
    sb.Append($"        {local_fn}\n");
    sb.Append($"        #else\n        {NoNative(c.Decl.Name)}\n        #endif\n");
    foreach(var a in f.Args)
      sb.Append($"        , new FuncArgSymbol(\"{a.name}\", {TypeRefCode(a.type)}, false)\n");
    sb.Append("      );\n");
    sb.Append("    }\n");
  }

  //NOTE: as metagen_bhl_bind binds an interface: its methods are called on the object as the native interface
  //NOTE: the C# declaration of a binding: bhl keeps an explicit Origin, go to definition of its LSP jumps there
  //      rather than to the generated registration; a player has no use for it (no paths, no objects), it shares
  //      BindConv.NoOrigin. A multiline argument, the caller goes on with ", .."
  static string OriginCode(SrcPos pos)
  {
    var origin = "new Origin()";
    if(pos?.File != null)
    {
      var file = Path.GetFullPath(pos.File).Replace('\\', '/').Replace("\"", "\\\"");
      origin = $"new Origin(\"{file}\", {pos.Line})";
    }
    return $"\n      #if BHL_FRONT || UNITY_EDITOR\n      {origin}\n      #else\n      {Conv}NoOrigin\n      #endif\n      ";
  }

  void EmitInterface(StringBuilder sb, Class c)
  {
    var name = Id(c.Decl.Name);
    sb.Append("  {\n");
    sb.Append("    var funcs = new List<FuncSymbol>();\n");
    foreach(var m in c.Methods)
      EmitFunc(sb, m, name + "_" + m.Name, "funcs", "__self." + (m.Decl.Native ?? m.Name), c.Self, false, add: true, owner: c.Decl.Name);
    sb.Append($"    var ifs = new InterfaceSymbolNative({OriginCode(c.Decl.Pos)}, \"{ShortName(c.Decl.Name)}\", {ProxyTypes(c.Decl.Inherits)},\n");
    sb.Append("      #if !BHL_FRONT\n");
    sb.Append($"      typeof({c.Self.Cs}),\n");
    sb.Append("      #else\n      null,\n      #endif\n");
    sb.Append("      funcs.ToArray()\n    );\n");
    sb.Append($"    {NsScope(NsRoot, c.Decl.Name)}.Define(ifs);\n");
    sb.Append("  }\n");
  }

  //NOTE: a native map type of a string key and a builtin value
  static void EmitMapProxy(StringBuilder sb, string name, TypeRef item)
  {
    sb.Append("#if !BHL_FRONT\n");
    sb.Append($"  t_{name} = NativeMapTypeSymbol.DefineOnce<string, {item.Native}>(types.ns, \"{name}\",\n");
    sb.Append("    (v) => v.str, (ktype, n) => Val.NewStr(n),\n");
    sb.Append($"    (v) => {Val2NativeExpr(item, "v")},\n");
    sb.Append($"    (vtype, n) => {{ var v = new Val(); {Native2Val(item, "n", "v")} return v; }},\n");
    sb.Append($"    types.T(\"string\"), {TypeRefCode(item)});\n");
    sb.Append("#else\n");
    sb.Append($"  NativeMapTypeSymbol.DefineOnce(types.ns, \"{name}\", types.T(\"string\"), {TypeRefCode(item)});\n");
    sb.Append("#endif\n");
  }

  //NOTE: the same native list type as metagen_bhl_bind defines, whichever registers first defines it
  static void EmitProxy(StringBuilder sb, string name, TypeRef item)
  {
    sb.Append("#if !BHL_FRONT\n");
    sb.Append($"  t_{name} = NativeListTypeSymbol.DefineOnce<{item.Native}>(types.ns, \"{name}\",\n");
    var v2n = Val2NativeExpr(item, "v");
    if(v2n != null)
      sb.Append($"    (v) => {v2n},\n");
    else
      sb.Append($"    (v) => {{ {item.Native} tmp = default; {Val2Native(item, "v", "tmp")} return tmp; }},\n");
    //NOTE: the value is the caller's: a function item stays in the list as well, so it's retained
    var retain = item.Kind == Kind.Func ? " v._refc?.Retain();" : "";
    sb.Append($"    (itype, n) => {{ var v = new Val(); {Native2Val(item, "n", "v")}{retain} return v; }},\n");
    sb.Append($"    {TypeRefCode(item)});\n");
    sb.Append("#else\n");
    sb.Append($"  NativeListTypeSymbol.DefineOnce(types.ns, \"{name}\", {TypeRefCode(item)});\n");
    sb.Append("#endif\n");
  }

  //NOTE: args are popped in reverse order, a default one only when it was passed
  static void ReadArgs(StringBuilder sb, Func f, string prefix, string indent)
  {
    var args = f.BhlArgs;
    int defaults = args.Count(a => a.def != null);
    int default_counter = 0;
    for(int i = args.Count; i-- > 0;)
    {
      var a = args[i];
      if(a.def != null)
      {
        ++default_counter;
        sb.Append($"{indent}if(!args_info.IsDefaultArgUsed({defaults - default_counter}))\n");
      }
      var pop = ConvExpr(a.type, "Pop", "exec");
      if(pop != null)
        sb.Append($"{indent}{prefix}{a.name} = {pop};\n");
      else
        sb.Append($"{indent}{{ var dv = exec.stack.Pop(); {Val2Native(a.type, "dv", prefix + a.name)} dv._refc?.Release(); }}\n");
      if(a.def != null)
        sb.Append($"{indent}else\n{indent}  {prefix}{a.name} = {a.def};\n");
    }
    //NOTE: the actual types are the first argument
    var type_args = f.TypeArgs;
    if(type_args.Count > 0)
      sb.Append($"{indent}var type_args = (TupleType)exec.stack.Pop().obj;\n");
    for(int i = 0; i < type_args.Count; ++i)
      sb.Append($"{indent}{prefix}{type_args[i].name} = {(type_args[i].type.IsNativeType ? $"{Conv}ToNativeType(type_args[{i}].Get())" : $"type_args[{i}].Get()")};\n");
  }

  //NOTE: the callback of a native compiled with BHL_FRONT: a host without Unity registers its declaration, a call names it.
  //      bhl's .cs bindings reader takes a lambda for a callback and doesn't read it
  static string NoNative(string name)
  {
    return $"(exec, args_info) => throw new System.NotImplementedException(\"Native '{name}' has no implementation (BHL_FRONT)\")";
  }

  //NOTE: owner is the BHL name of the class or the interface of a method.
  //      callee is null for a [BhlCoroutine] class; self is the class of a method, passed to the callee first if self_arg;
  //      is_static for a static class method; bhl_name if it's not f.Name (an operator); add: scope is a list
  //      of the funcs (of an interface) rather than a scope to define it in
  void EmitFunc(StringBuilder sb, Func f, string local_fn, string scope, string callee, TypeRef self, bool self_arg, bool is_static = false, string bhl_name = null, bool add = false, string owner = null)
  {
    sb.Append("  {\n");
    sb.Append("    #if !BHL_FRONT\n");
    sb.Append($"    static bhl.Coroutine {local_fn}(VM.ExecState exec, FuncArgsInfo args_info)\n    {{\n");
    if(f.Decl.CoroClass != null)
      EmitCoroCall(sb, f);
    else
      EmitDirectCall(sb, f, callee, self, self_arg);
    sb.Append("    }\n");
    sb.Append("    #endif\n\n");

    var attrib = (f.IsCoroutine ? "FuncAttrib.Coro" : "FuncAttrib.None") + (is_static ? " | FuncAttrib.Static" : "");
    var type_args = f.TypeArgs;
    for(int i = 0; i < type_args.Count; ++i)
      sb.Append($"    var {type_args[i].type.TypeParam} = new TypeParamType(\"{type_args[i].type.TypeParam}\", {i});\n");
    var type_params = type_args.Count == 0 ? "" : $"new TypeParamType[] {{ {string.Join(", ", type_args.Select(a => a.type.TypeParam))} }}, ";
    sb.Append($"    var fn = new FuncSymbolNative({OriginCode(f.Decl.Pos)}, \"{ShortName(bhl_name ?? f.Name)}\", {type_params}{attrib}, {TypeRefCode(f.Ret)}, {f.Args.Count(a => a.def != null)},\n");
    sb.Append("      #if !BHL_FRONT\n");
    sb.Append($"      {local_fn}\n");
    sb.Append($"      #else\n      {NoNative((owner == null ? "" : owner + ".") + (bhl_name ?? f.Name))}\n      #endif\n");
    foreach(var a in f.BhlArgs)
      sb.Append($"      , new FuncArgSymbol(\"{a.name}\", {TypeRefCode(a.type)}, false)\n");
    sb.Append("    );\n");
    sb.Append($"    {scope}.{(add ? "Add" : "Define")}(fn);\n");
    sb.Append("  }\n");
  }

  static void EmitDirectCall(StringBuilder sb, Func f, string callee, TypeRef self, bool self_arg)
  {
    if(self != null)
    {
      sb.Append("      ref var dv_self = ref exec.GetSelfRef();\n");
      //NOTE: straight into the Val's own holder (copying first only if somebody else holds it),
      //      so a method which changes self needs no write back - see SelfDone
      if(self.Kind == Kind.Pooled)
        sb.Append($"      ref var __self = ref ValHolder<{self.Cs}>.MutableRef(ref dv_self);\n");
      else
      {
        sb.Append($"      {self.Native} __self = default;\n");
        sb.Append($"      {Val2Native(self, "dv_self", "__self")}\n");
      }
    }
    foreach(var a in f.Args)
      sb.Append($"      {a.type.Native} __{a.name} = default;\n");
    ReadArgs(sb, f, "__", "      ");
    if(self != null)
      sb.Append("      exec.stack.Pop(); //pop self\n");
    var call_args = f.Args.Select(a => "__" + a.name);
    if(f.PassVm != null)
      call_args = call_args.Prepend(f.PassVm);
    if(self_arg)
      call_args = call_args.Prepend("__self");
    //NOTE: an operator method calls the C# operator of the native type
    var call = f.Decl.Op != null ? string.Join($" {f.Decl.Op} ", call_args) : $"{callee}({string.Join(", ", call_args)})";
    if(f.IsTask)
    {
      EmitTaskCall(sb, f, call, self);
      return;
    }
    sb.Append("      ");
    if(f.Ret.Kind != Kind.Void)
      sb.Append("var return_val = ");
    sb.Append($"{call};\n");
    if(self != null)
      sb.Append($"      {SelfDone(self)}\n");
    if(f.Ret.Kind != Kind.Void)
      ReturnVal(sb, f.Ret, "return_val", "      ");
    foreach(var a in f.Args)
    {
      var dispose = DisposeArg(a.type, "__" + a.name);
      if(dispose != null)
        sb.Append($"      {dispose}\n");
    }
    sb.Append("      return null;\n");
  }

  //NOTE: as metagen_bhl_bind binds a direct @bhl_coroutine: the scope makes the task live as long as the call,
  //      the result is pushed when the task completes
  //NOTE: as metagen_bhl_bind: a value type self is written back, the method may have changed it,
  //      a reference one is released
  static string SelfDone(TypeRef self)
  {
    if(self.Kind == Kind.CustomRW)
      return "dv_self.Encode(__self);";
    return "dv_self._refc?.Release();";
  }

  static void EmitTaskCall(StringBuilder sb, Func f, string call, TypeRef self)
  {
    sb.Append("      var scope = global::BitGames.BHL.BhlTaskScope.Enter();\n");
    sb.Append("      try\n      {\n");
    sb.Append($"        var task = {call};\n");
    if(self != null)
      sb.Append($"        {SelfDone(self)}\n");
    sb.Append("        return global::BitGames.BHL.BhlTaskCoroutine.New(exec, scope, task");
    if(f.Ret.Kind != Kind.Void)
    {
      sb.Append($", {(f.Ret.TypeParam == null ? "static " : "")}(exec, return_val) =>\n        {{\n");
      ReturnVal(sb, f.Ret, "return_val", "          ");
      sb.Append("        }");
    }
    sb.Append(");\n");
    sb.Append("      }\n      finally\n      {\n        scope.Exit();\n      }\n");
  }

  //NOTE: Exec and Cleanup of a [BhlCoroutine] class take exec (void Cleanup(VM.ExecState exec)) or nothing
  //      (void Cleanup()), the latter is callable from C# without a VM
  static bool TakesExec(MethodDecl m, string name)
  {
    if(m.ReturnType.Text == "void" && m.Params.Count == 1 && IsExec(m.Params[0].Type))
      return true;
    if(m.ReturnType.Text == "void" && m.Params.Count == 0)
      return false;
    throw new GenException(m.Pos, $"expected void {name}(VM.ExecState exec) or void {name}()");
  }

  //NOTE: Exec of a [BhlCoroutine] class: void Exec(VM.ExecState exec) sets exec.status itself, bool Exec() returns
  //      true while running, its results are out parameters (bool Exec(out T result)) set by the last call
  static string CoroExecCall(Func f)
  {
    var m = f.Decl.CoroExec;
    var n = f.RetItems.Count;
    if(m.Params.Count == 1 && m.ReturnType.Text == "void" && IsExec(m.Params[0].Type))
      return "Exec(exec);";
    if(m.ReturnType.Text != "bool" || m.Params.Count != n || m.Params.Any(p => p.Modifiers != "out"))
      throw new GenException(m.Pos, $"expected void Exec(VM.ExecState exec) or bool Exec({string.Join(", ", f.RetItems.Select((t, i) => $"out {t.Native} r{i}"))})");
    var outs = string.Join(", ", Enumerable.Range(0, n).Select(i => $"out var r{i}"));
    var ret = n == 0 ? "" : $"\n    else\n      ReturnValue(exec, {string.Join(", ", Enumerable.Range(0, n).Select(i => "r" + i))});";
    return $"if(Exec({outs}))\n      exec.status = BHS.RUNNING;{ret}";
  }

  //NOTE: starts the [BhlCoroutine] class
  static void EmitCoroCall(StringBuilder sb, Func f)
  {
    sb.Append($"      var coro = CoroutinePool.New<{f.Decl.CoroClass}>(exec.vm);\n");
    sb.Append("      coro.Init(exec, args_info);\n");
    sb.Append("      return coro;\n");
  }

  //NOTE: the generated part of a [BhlCoroutine] class: its args read and passed to its Init(exec, ..); with a disposable
  //      one (a func) they're a field living as long as the coroutine, released when it ends, else locals
  static void EmitPartial(StringBuilder sb, Func f)
  {
    sb.Append($"public partial class {f.Decl.CoroClass} : bhl.Coroutine\n{{\n");

    //NOTE: a field only for the disposable args, else they're the locals of Init
    bool args_field = f.HasArgs && f.HasDisposableArgs;
    if(args_field)
    {
      sb.Append("  struct Args : IDisposable\n  {\n");
      foreach(var a in f.Args)
        sb.Append($"    public {a.type.Native} {a.name};\n");
      sb.Append("\n    public void Dispose()\n    {\n");
      foreach(var a in f.Args)
      {
        var dispose = DisposeArg(a.type, a.name);
        if(dispose != null)
          sb.Append($"      {dispose}\n");
      }
      sb.Append("    }\n");
      sb.Append("  }\n\n");
      sb.Append("  Args args;\n\n");
    }

    if(f.HasReturnValue)
    {
      sb.Append($"  static public void ReturnValue(VM.ExecState exec{string.Concat(f.RetItems.Select((t, i) => $", {t.Native} v{i}"))})\n  {{\n");
      //NOTE: items are pushed from the last one
      for(int i = f.RetItems.Count; i-- > 0;)
        sb.Append($"    {{ var dv{i} = new Val(); {Native2Val(f.RetItems[i], "v" + i, "dv" + i)} exec.stack.Push(dv{i}); }}\n");
      sb.Append("  }\n\n");
    }

    var prefix = args_field ? "args." : "__";
    sb.Append("  public void Init(VM.ExecState exec, FuncArgsInfo args_info)\n  {\n");
    if(!args_field)
    {
      foreach(var a in f.Args)
        sb.Append($"    {a.type.Native} __{a.name} = default;\n");
    }
    ReadArgs(sb, f, prefix, "    ");
    sb.Append($"    Init({string.Join(", ", (f.Decl.CoroInitExec ? new[] { "exec" } : new string[0]).Concat(f.Args.Select(a => prefix + a.name)))});\n  }}\n\n");
    sb.Append($"  public override void Tick(VM.ExecState exec)\n  {{\n    {CoroExecCall(f)}\n  }}\n\n");
    sb.Append($"  public override void Destruct(VM.ExecState exec)\n  {{\n    Cleanup({(TakesExec(f.Decl.CoroCleanup, "Cleanup") ? "exec" : "")});\n");
    if(args_field)
      sb.Append("    args.Dispose();\n    args = default;\n");
    sb.Append("  }\n}\n\n");
  }
}
