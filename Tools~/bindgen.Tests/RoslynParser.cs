using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

internal class RoslynParser : ICsParser
{
  readonly CSharpParseOptions parse_opts;

  public RoslynParser(IEnumerable<string> defines)
  {
    parse_opts = CSharpParseOptions.Default
      .WithLanguageVersion(LanguageVersion.Latest)
      .WithPreprocessorSymbols(defines);
  }

  CompilationUnitSyntax Parse(string file, string src)
  {
    return (CompilationUnitSyntax)CSharpSyntaxTree.ParseText(src, parse_opts, file).GetRoot();
  }

  static SrcPos Pos(SyntaxNode node)
  {
    var span = node.GetLocation().GetLineSpan();
    return new SrcPos { File = span.Path, Line = span.StartLinePosition.Line + 1, Col = span.StartLinePosition.Character + 1 };
  }

  public void ParseDecls(string file, string src, CsDecls decls)
  {
    var root = Parse(file, src);

    foreach(var i in root.DescendantNodes().OfType<InterfaceDeclarationSyntax>())
    {
      var class_attr = FindAttr(i.AttributeLists, "BhlClass");
      if(class_attr != null)
        decls.Classes.Add(Class(i, class_attr, Usings(root)));
      var iface_attr = FindAttr(i.AttributeLists, "BhlInterface");
      if(iface_attr != null)
      {
        var iface = Class(i, iface_attr, Usings(root));
        iface.IsInterface = true;
        decls.Classes.Add(iface);
      }
    }

    foreach(var c in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
    {
      var attr = FindAttr(c.AttributeLists, "BhlCoroutine");
      if(attr != null)
        decls.Coroutines.Add(CoroutineClass(c, attr, Usings(root)));
    }

    foreach(var t in root.DescendantNodes().OfType<TypeDeclarationSyntax>())
    {
      var attr = FindAttr(t.AttributeLists, "BhlAttr");
      if(attr == null)
        continue;
      bool named = attr.ArgumentList?.Arguments.Count > 0;
      var decl = new AttrDecl { Name = named ? StringArg(attr, 0) : t.Identifier.Text, NameGiven = named, Target = FullName(t), Ns = Ns(t), Pos = Pos(t) };
      foreach(var f in t.Members.OfType<FieldDeclarationSyntax>().Where(f => !f.Modifiers.Any(SyntaxKind.StaticKeyword) && !f.Modifiers.Any(SyntaxKind.ConstKeyword)))
      {
        foreach(var v in f.Declaration.Variables)
        {
          decl.Fields.Add(new FieldDecl {
            Name = v.Identifier.Text,
            Type = Type(f.Declaration.Type),
            Get = f.Modifiers.Any(SyntaxKind.PublicKeyword) || f.Modifiers.Any(SyntaxKind.InternalKeyword),
            Set = !f.Modifiers.Any(SyntaxKind.ReadOnlyKeyword),
            IsField = true,
            Usings = Usings(root),
            Pos = Pos(v),
          });
        }
      }
      decls.AttrDecls.Add(decl);
    }

    //NOTE: a carrier type can hold any number of them, its own name means nothing
    foreach(var attr in root.DescendantNodes().OfType<AttributeSyntax>().Where(a => IsAttr(a, "BhlEnum")))
    {
      var eargs = attr.ArgumentList?.Arguments;
      int eidx = eargs != null && eargs.Value.Count > 0 && eargs.Value[0].Expression is TypeOfExpressionSyntax ? 0 : 1;
      if(eargs == null || eargs.Value.Count <= eidx || !(eargs.Value[eidx].Expression is TypeOfExpressionSyntax etype))
        throw new GenException(Pos(attr), "expected [BhlEnum(typeof(T))] or [BhlEnum(\"Name\", typeof(T))]");
      decls.EnumDecls.Add(new EnumDecl {
        Name = eidx == 0 ? LastName(etype.Type) : StringArg(attr, 0),
        NativeType = Type(etype.Type),
        Usings = Usings(root),
        Pos = Pos(attr),
      });
    }

    //NOTE: the declarations form is on a type, [BhlBind] on a method is read from the sources
    foreach(var attr in root.DescendantNodes().OfType<AttributeSyntax>().Where(a => a.Parent?.Parent is BaseTypeDeclarationSyntax))
    {
      if(!IsAttr(attr, "BhlBind"))
        continue;

      var args = attr.ArgumentList?.Arguments;
      if(args == null || args.Value.Count < 1 || !(args.Value[0].Expression is TypeOfExpressionSyntax type_of) || args.Value[0].NameEquals != null)
        throw new GenException(Pos(attr), "expected [BhlBind(typeof(T), nameof(T.M), ...)]");

      var type = LastName(type_of.Type);
      var decl_ns = Ns(attr.Parent.Parent);
      var names = args.Value.Skip(1).Where(a => a.NameEquals == null).ToList();
      var except = args.Value.Skip(1).Where(a => a.NameEquals != null).ToList();
      if(except.Count > 1 || except.Count == 1 && (except[0].NameEquals.Name.Identifier.Text != "Except" || ArrayItems(except[0].Expression) == null || names.Count > 0))
        throw new GenException(Pos(except.Last()), "expected Except = new[] { nameof(T.M), ... } without the names to bind");
      foreach(var arg in names)
        decls.Binds.Add(new BindDecl { Type = type, Name = MemberName(arg.Expression), DeclNs = decl_ns, Pos = Pos(arg) });
      if(names.Count == 0)
      {
        decls.BindAlls.Add(new BindAllDecl {
          Type = type,
          DeclNs = decl_ns,
          Except = except.SelectMany(a => ArrayItems(a.Expression)).Select(e => new BindDecl { Type = type, Name = MemberName(e), Pos = Pos(e) }).ToList(),
          Pos = Pos(attr),
        });
      }
    }
  }

  //NOTE: the items of new[] { .. } or new T[] { .. }, null if it's not one
  static IEnumerable<ExpressionSyntax> ArrayItems(ExpressionSyntax expr)
  {
    if(expr is ImplicitArrayCreationExpressionSyntax implicit_arr)
      return implicit_arr.Initializer.Expressions;
    if(expr is ArrayCreationExpressionSyntax arr && arr.Initializer != null)
      return arr.Initializer.Expressions;
    return null;
  }

  static bool IsAttr(AttributeSyntax attr, string name)
  {
    var attr_name = LastName(attr.Name);
    return attr_name == name || attr_name == name + "Attribute";
  }

  static bool HasAttr(SyntaxList<AttributeListSyntax> lists, string name)
  {
    return FindAttr(lists, name) != null;
  }

  static AttributeSyntax FindAttr(SyntaxList<AttributeListSyntax> lists, string name)
  {
    return lists.SelectMany(l => l.Attributes).FirstOrDefault(a => IsAttr(a, name));
  }

  static string StringArg(AttributeSyntax attr, int idx)
  {
    var args = attr.ArgumentList?.Arguments;
    if(args == null || args.Value.Count <= idx || !(args.Value[idx].Expression is LiteralExpressionSyntax lit) || !lit.IsKind(SyntaxKind.StringLiteralExpression))
      throw new GenException(Pos(attr), $"expected a string argument #{idx + 1}");
    return lit.Token.ValueText;
  }

  static MemberRef MemberRefOf(ExpressionSyntax expr)
  {
    if(expr is InvocationExpressionSyntax inv && inv.Expression is IdentifierNameSyntax id && id.Identifier.Text == "nameof"
        && inv.ArgumentList.Arguments.Count == 1)
    {
      var arg = inv.ArgumentList.Arguments[0].Expression;
      if(arg is MemberAccessExpressionSyntax ma)
        return new MemberRef { Type = LastName(ma.Expression), Name = ma.Name.Identifier.Text, Pos = Pos(expr) };
      return new MemberRef { Name = LastName(arg), Pos = Pos(expr) };
    }
    if(expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression))
      return new MemberRef { Name = lit.Token.ValueText, Pos = Pos(expr) };
    throw new GenException(Pos(expr), "expected nameof(T.Member) or a string");
  }

  static ClassDecl Class(InterfaceDeclarationSyntax i, AttributeSyntax attr, List<string> usings)
  {
    var args = attr.ArgumentList?.Arguments;
    //NOTE: without the name first the BHL name is the interface's
    int type_idx = args != null && args.Value.Count > 0 && args.Value[0].Expression is TypeOfExpressionSyntax ? 0 : 1;
    var attr_name = LastName(attr.Name);
    if(args == null || args.Value.Count <= type_idx || !(args.Value[type_idx].Expression is TypeOfExpressionSyntax type_of))
      throw new GenException(Pos(attr), $"expected [{attr_name}(typeof(T), ...)] or [{attr_name}(\"Name\", typeof(T), ...)]");
    var decl = new ClassDecl {
      Name = type_idx == 0 ? i.Identifier.Text : StringArg(attr, 0),
      NameGiven = type_idx == 1,
      DeclName = i.Identifier.Text,
      Ns = Ns(i),
      Bases = i.BaseList?.Types.Select(b => LastName(b.Type)).ToList() ?? new List<string>(),
      NativeType = Type(type_of.Type),
      Usings = usings,
      Pos = Pos(i),
    };
    foreach(var named in args.Value.Skip(type_idx + 1))
    {
      if(named.NameEquals == null)
      {
        decl.MemberRefs.Add(MemberRefOf(named.Expression));
        continue;
      }
      var prop = named.NameEquals.Name.Identifier.Text;
      if(prop == "Parent" && named.Expression is LiteralExpressionSyntax p && p.IsKind(SyntaxKind.StringLiteralExpression))
        decl.Parent = p.Token.ValueText;
      //NOTE: ValueType = ValueTypeEncoding.Custom - the member's name alone, as the hand parser reads it
      else if(prop == "ValueType" && named.Expression is MemberAccessExpressionSyntax ma)
        decl.ValueType = ValueTypeEncodings.Parse(ma.Name.Identifier.Text, Pos(named));
      else if(prop == "New" && named.Expression is LiteralExpressionSyntax n && (n.IsKind(SyntaxKind.TrueLiteralExpression) || n.IsKind(SyntaxKind.FalseLiteralExpression)))
        decl.New = n.IsKind(SyntaxKind.TrueLiteralExpression);
      else if((prop == "Implements" || prop == "Inherits") && ArrayItems(named.Expression) is var items && items != null
        && items.All(e => e is LiteralExpressionSyntax s && s.IsKind(SyntaxKind.StringLiteralExpression)))
        (prop == "Implements" ? decl.Implements : decl.Inherits).AddRange(items.Select(e => ((LiteralExpressionSyntax)e).Token.ValueText));
      else
        throw new GenException(Pos(named), "expected Parent = \"..\", New = true|false, ValueType = ValueTypeEncoding.Auto|Inline|Custom|Pooled, Implements or Inherits = new[] { \"..\" }");
    }

    foreach(var member in i.Members)
    {
      if(member is PropertyDeclarationSyntax prop)
      {
        var accessors = prop.AccessorList?.Accessors;
        if(accessors == null)
          throw new GenException(Pos(prop), "expected { get; set; } accessors");
        var native = FindAttr(prop.AttributeLists, "BhlNative");
        decl.Fields.Add(new FieldDecl {
          Name = prop.Identifier.Text,
          Type = Type(prop.Type),
          Get = accessors.Value.Any(a => a.IsKind(SyntaxKind.GetAccessorDeclaration)),
          Set = accessors.Value.Any(a => a.IsKind(SyntaxKind.SetAccessorDeclaration)),
          Native = native != null ? StringArg(native, 0) : null,
          Stored = HasAttr(prop.AttributeLists, "BhlStored"),
          BhlType = BhlTypeArg(prop.AttributeLists),
          Usings = usings,
          Pos = Pos(prop),
        });
      }
      //NOTE: a private one is a helper of the bodies, it's not bound
      else if(member is MethodDeclarationSyntax m && !m.Modifiers.Any(SyntaxKind.PrivateKeyword))
      {
        var method = Method(m, null, usings);
        var native = FindAttr(m.AttributeLists, "BhlNative");
        method.Native = native != null ? StringArg(native, 0) : null;
        var op = FindAttr(m.AttributeLists, "BhlOp");
        method.Op = op != null ? StringArg(op, 0) : null;
        method.IsStatic = HasAttr(m.AttributeLists, "BhlStatic") || op != null;
        method.IsCtor = HasAttr(m.AttributeLists, "BhlCtor");
        method.HasBody = m.Body != null || m.ExpressionBody != null;
        if(method.HasBody && !m.Modifiers.Any(SyntaxKind.StaticKeyword))
          throw new GenException(Pos(m), $"a method with a body in '{i.Identifier.Text}' is expected static");
        decl.Methods.Add(method);
      }
      //NOTE: a constant is for the bodies, it's not bound
      else if(!(member is FieldDeclarationSyntax fld && fld.Modifiers.Any(SyntaxKind.ConstKeyword)) && !(member is MethodDeclarationSyntax))
        throw new GenException(Pos(member), "only properties, methods and constants are expected in a [BhlClass] interface");
    }
    return decl;
  }

  //NOTE: a [BhlCoroutine] class, see MethodDecl.CoroClass
  static MethodDecl CoroutineClass(ClassDeclarationSyntax c, AttributeSyntax attr, List<string> usings)
  {
    MethodDecl One(string name)
    {
      var ms = c.Members.OfType<MethodDeclarationSyntax>().Where(m => m.Identifier.Text == name).ToList();
      if(ms.Count != 1)
        throw new GenException(Pos(c), $"expected one {name}(..) in [BhlCoroutine] class '{c.Identifier.Text}'");
      return Method(ms[0], null, usings);
    }
    var decl = One("Init");
    decl.CoroInitExec = decl.Params.Count > 0 && decl.Params[0].Type.Name == "ExecState";
    if(decl.CoroInitExec)
      decl.Params.RemoveAt(0);
    decl.CoroExec = One("Exec");
    decl.CoroCleanup = One("Cleanup");
    TypeDecl returns = null;
    foreach(var arg in attr.ArgumentList?.Arguments ?? default)
    {
      if(arg.NameEquals == null && arg.Expression is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression))
        decl.BhlName = lit.Token.ValueText;
      else if(arg.NameEquals?.Name.Identifier.Text == "Returns" && arg.Expression is TypeOfExpressionSyntax type_of)
        returns = Type(type_of.Type);
      else
        throw new GenException(Pos(arg), "expected [BhlCoroutine(\"Name\", Returns = typeof(T))], both optional");
    }
    decl.ReturnType = CoroReturns.Of(decl.CoroExec, returns, Pos(attr));
    decl.Name = c.Identifier.Text;
    decl.CoroClass = c.Identifier.Text;
    decl.DeclNs = Ns(c);
    decl.IsCoroutine = true;
    decl.Pos = Pos(c);
    return decl;
  }

  static string BhlTypeArg(SyntaxList<AttributeListSyntax> lists)
  {
    var attr = FindAttr(lists, "BhlType");
    return attr != null && BhlTypeOfArg(lists) == null ? StringArg(attr, 0) : null;
  }

  static TypeDecl BhlTypeOfArg(SyntaxList<AttributeListSyntax> lists)
  {
    var attr = FindAttr(lists, "BhlType");
    var args = attr?.ArgumentList?.Arguments;
    return args?.Count == 1 && args.Value[0].Expression is TypeOfExpressionSyntax type_of ? Type(type_of.Type) : null;
  }

  static MethodDecl Method(MethodDeclarationSyntax m, string target, List<string> usings)
  {
    return new MethodDecl {
      Name = m.Identifier.Text,
      Target = target,
      IsStatic = m.Modifiers.Any(SyntaxKind.StaticKeyword),
      IsCoroutine = HasAttr(m.AttributeLists, "BhlCoroutine"),
      IsGeneric = m.TypeParameterList != null,
      ReturnType = Type(m.ReturnType),
      ReturnBhlType = BhlTypeArg(new SyntaxList<AttributeListSyntax>(m.AttributeLists.Where(l => l.Target?.Identifier.Text == "return"))),
      Params = m.ParameterList.Parameters.Select(p => new ParamDecl {
        Name = p.Identifier.Text,
        Type = Type(p.Type),
        Default = FindAttr(p.AttributeLists, "BhlDefault") is AttributeSyntax def ? StringArg(def, 0) : p.Default?.Value.ToString(),
        Modifiers = p.Modifiers.ToString(),
        IsCoroutine = HasAttr(p.AttributeLists, "BhlCoroutine"),
        BhlType = BhlTypeArg(p.AttributeLists),
        BhlTypeOf = BhlTypeOfArg(p.AttributeLists),
        TypeParam = FindAttr(p.AttributeLists, "BhlTypeParam") is AttributeSyntax tp ? (tp.ArgumentList?.Arguments.Count > 0 ? StringArg(tp, 0) : "T") : null,
        Pos = Pos(p),
      }).ToList(),
      Usings = usings,
      Pos = Pos(m),
    };
  }

  static string MemberName(ExpressionSyntax expr)
  {
    if(expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression))
      return lit.Token.ValueText;
    if(expr is InvocationExpressionSyntax inv && inv.Expression is IdentifierNameSyntax id && id.Identifier.Text == "nameof"
        && inv.ArgumentList.Arguments.Count == 1)
      return LastName(inv.ArgumentList.Arguments[0].Expression);
    throw new GenException(Pos(expr), "expected nameof(T.M) or a string");
  }

  static string LastName(SyntaxNode node)
  {
    switch(node)
    {
      case IdentifierNameSyntax id:
        return id.Identifier.Text;
      case QualifiedNameSyntax q:
        return q.Right.Identifier.Text;
      case AliasQualifiedNameSyntax a:
        return a.Name.Identifier.Text;
      case MemberAccessExpressionSyntax ma:
        return ma.Name.Identifier.Text;
      default:
        throw new GenException(Pos(node), $"expected a name, got '{node}'");
    }
  }

  public void ParseSource(string file, string src, HashSet<string> bound_types, CsDecls decls)
  {
    var root = Parse(file, src);

    foreach(var e in root.DescendantNodes().OfType<EnumDeclarationSyntax>())
    {
      decls.Enums.Add(e.Identifier.Text);
      //NOTE: the member and the text it's assigned, then the same Resolve the hand parser calls -
      //      working the numbers out twice is how the two would come to disagree
      var members = e.Members
        .Select(m => (m.Identifier.Text, m.EqualsValue?.Value.ToString()))
        .ToList();
      decls.EnumSources.Add(new EnumSource {
        Name = e.Identifier.Text, Ns = Ns(e),
        Values = EnumValues.Resolve(members, e.Identifier.Text, Pos(e)), Pos = Pos(e),
      });
    }

    List<string> usings = null;
    foreach(var c in root.DescendantNodes().OfType<TypeDeclarationSyntax>())
    {
      if(!(c is ClassDeclarationSyntax || c is StructDeclarationSyntax || c is InterfaceDeclarationSyntax))
        continue;
      //NOTE: a declaration isn't a native type, though it may be named as one
      if(FindAttr(c.AttributeLists, "BhlClass") != null || FindAttr(c.AttributeLists, "BhlInterface") != null)
        continue;
      //NOTE: a type with [BhlBind] methods is bound as a whole here, so their overloads are found too
      if(!bound_types.Contains(c.Identifier.Text) && !c.Members.OfType<MethodDeclarationSyntax>().Any(m => FindAttr(m.AttributeLists, "BhlBind") != null))
        continue;
      usings ??= Usings(root);
      var target = FullName(c);
      var type = c.Identifier.Text;
      foreach(var member in c.Members)
      {
        var bind = member is MethodDeclarationSyntax bm ? FindAttr(bm.AttributeLists, "BhlBind") : null;
        //NOTE: the generated code needs access, without a modifier only an interface member is public
        bool accessible = c is InterfaceDeclarationSyntax ||
          member.Modifiers.Any(SyntaxKind.PublicKeyword) || member.Modifiers.Any(SyntaxKind.InternalKeyword);
        if(bind != null && (!accessible || member.Modifiers.Any(SyntaxKind.ProtectedKeyword) || !member.Modifiers.Any(SyntaxKind.StaticKeyword)))
          throw new GenException(Pos(bind), $"[BhlBind] is expected on a public or internal static method, '{type}.{((MethodDeclarationSyntax)member).Identifier.Text}' isn't one");
        if(!accessible || member.Modifiers.Any(SyntaxKind.ProtectedKeyword))
          continue;
        if(member is MethodDeclarationSyntax m)
        {
          var key = (type, m.Identifier.Text);
          if(!HasAttr(c.AttributeLists, "BhlBind"))
            decls.NoteMember(type, m.Identifier.Text, Ns(c));
          if(!decls.Methods.TryGetValue(key, out var list))
            decls.Methods[key] = list = new List<MethodDecl>();
          list.Add(Method(m, target, usings));
          if(bind != null)
          {
            var args = bind.ArgumentList?.Arguments;
            if(args != null && args.Value.Count > 1)
              throw new GenException(Pos(bind), "expected [BhlBind] or [BhlBind(\"Name\")] on a method");
            decls.Binds.Add(new BindDecl {
              Type = type,
              Name = m.Identifier.Text,
              BhlName = args != null && args.Value.Count == 1 ? StringArg(bind, 0) : null,
              Pos = Pos(bind),
            });
          }
        }
        else if(member is FieldDeclarationSyntax f && !f.Modifiers.Any(SyntaxKind.StaticKeyword) && !f.Modifiers.Any(SyntaxKind.ConstKeyword))
        {
          foreach(var v in f.Declaration.Variables)
          {
            decls.NoteMember(type, v.Identifier.Text, Ns(c));
            decls.Fields[(type, v.Identifier.Text)] = new FieldDecl {
              Name = v.Identifier.Text,
              Type = Type(f.Declaration.Type),
              Get = true,
              Set = !f.Modifiers.Any(SyntaxKind.ReadOnlyKeyword),
              IsField = true,
              Usings = usings,
              Pos = Pos(v),
            };
          }
        }
        else if(member is PropertyDeclarationSyntax p && !p.Modifiers.Any(SyntaxKind.StaticKeyword))
        {
          var accessors = p.AccessorList?.Accessors;
          bool Has(SyntaxKind kind) => accessors?.Any(a => a.IsKind(kind) && !a.Modifiers.Any(SyntaxKind.PrivateKeyword) && !a.Modifiers.Any(SyntaxKind.ProtectedKeyword)) ?? false;
          decls.NoteMember(type, p.Identifier.Text, Ns(c));
          decls.Fields[(type, p.Identifier.Text)] = new FieldDecl {
            Name = p.Identifier.Text,
            Type = Type(p.Type),
            //NOTE: an expression bodied property is get only
            Get = p.ExpressionBody != null || Has(SyntaxKind.GetAccessorDeclaration),
            Set = Has(SyntaxKind.SetAccessorDeclaration),
            Usings = usings,
            Pos = Pos(p),
          };
        }
      }
    }
  }

  static List<string> Usings(CompilationUnitSyntax root)
  {
    return root.DescendantNodes().OfType<UsingDirectiveSyntax>()
      .Where(u => u.Alias == null && !u.StaticKeyword.IsKind(SyntaxKind.StaticKeyword) && u.Name != null)
      .Select(u => u.Name.ToString())
      .ToList();
  }

  static TypeDecl Type(TypeSyntax t)
  {
    var decl = new TypeDecl { Text = t.ToString(), Pos = Pos(t) };
    if(t is PredefinedTypeSyntax p)
      decl.Keyword = p.Keyword.Text;
    else if(t is TupleTypeSyntax tuple)
      decl.TupleItems = tuple.Elements.Select(e => Type(e.Type)).ToList();
    else
    {
      var last = t is QualifiedNameSyntax q ? q.Right : t is AliasQualifiedNameSyntax a ? a.Name : t as SimpleNameSyntax;
      if(last != null)
      {
        decl.Name = last.Identifier.Text;
        if(last is GenericNameSyntax g)
          decl.GenericArgs = g.TypeArgumentList.Arguments.Select(Type).ToList();
      }
    }
    return decl;
  }

  //NOTE: the namespace a node is declared in, null if none (as the hand parser)
  static string Ns(SyntaxNode node)
  {
    var parts = node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Select(n => n.Name.ToString()).Reverse().ToList();
    return parts.Count > 0 ? string.Join(".", parts) : null;
  }

  static string FullName(TypeDeclarationSyntax c)
  {
    var parts = new List<string>();
    for(SyntaxNode n = c; n != null; n = n.Parent)
    {
      if(n is TypeDeclarationSyntax t)
        parts.Add(t.Identifier.Text);
      else if(n is BaseNamespaceDeclarationSyntax ns)
        parts.Add(ns.Name.ToString());
    }
    parts.Reverse();
    return string.Join(".", parts);
  }
}
