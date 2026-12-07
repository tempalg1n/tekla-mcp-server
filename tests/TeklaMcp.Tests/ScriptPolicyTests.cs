using System.Linq;
using TeklaMcp.Scripting;
using Xunit;

namespace TeklaMcp.Tests;

public class ScriptPolicyTests
{
    private const string InnocentScript =
        "var model = new Model();\n" +
        "var e = model.GetModelObjectSelector().GetAllObjectsWithType(ModelObject.ModelObjectEnum.BEAM);\n" +
        "var n = 0;\n" +
        "while (e.MoveNext()) n++;\n" +
        "Print(n);\n" +
        "new { Beams = n }\n";

    [Fact]
    public void Allows_innocent_read_script()
    {
        Assert.Empty(ScriptPolicy.Validate(InnocentScript, allowMutations: false));
    }

    [Theory]
    [InlineData("File.ReadAllText(\"/etc/passwd\")")]
    [InlineData("System.IO.File.Delete(\"x\")")]
    [InlineData("var p = new Process();")]
    [InlineData("Environment.Exit(1);")]
    [InlineData("var c = new HttpClient();")]
    [InlineData("typeof(int).Assembly.GetTypes();")]
    [InlineData("Type.GetType(\"System.Console\").GetMethod(\"WriteLine\").Invoke(null, null);")]
    [InlineData("dynamic value = GetSomething();")]
    [InlineData("Console.WriteLine(\"breaks the MCP protocol\");")]
    [InlineData("var t = new Thread(() => {});")]
    public void Bans_dangerous_identifiers(string code)
    {
        Assert.NotEmpty(ScriptPolicy.Validate(code, allowMutations: false));
    }

    [Theory]
    [InlineData("#r \"System.Net.Http\"\nvar x = 1;")]
    [InlineData("#load \"other.csx\"\nvar x = 1;")]
    public void Bans_preprocessor_directives(string code)
    {
        Assert.Contains(ScriptPolicy.Validate(code, allowMutations: false),
            v => v.Contains("Preprocessor"));
    }

    [Theory]
    [InlineData("var sw = System.Diagnostics.Stopwatch.StartNew();\nsw.ElapsedMilliseconds")]
    [InlineData("var sw = new System.Diagnostics.Stopwatch();\nsw.Start();\nsw.Stop();")]
    public void Allows_fully_qualified_stopwatch_for_timing(string code)
    {
        Assert.Empty(ScriptPolicy.Validate(code, allowMutations: false));
    }

    [Theory]
    [InlineData("using System.Diagnostics;\nvar sw = Stopwatch.StartNew();")] // namespace import stays banned
    [InlineData("System.Diagnostics.Process.Start(\"cmd\");")]
    [InlineData("var d = System.Diagnostics.Debug.Listeners;")]
    public void Stopwatch_exception_does_not_open_the_rest_of_diagnostics(string code)
    {
        Assert.NotEmpty(ScriptPolicy.Validate(code, allowMutations: false));
    }

    [Fact]
    public void Bans_await()
    {
        Assert.Contains(ScriptPolicy.Validate("await System.Something.Do();", allowMutations: false),
            v => v.Contains("await"));
    }

    [Fact]
    public void Bans_disallowed_usings()
    {
        var violations = ScriptPolicy.Validate("using System.Xml;\nvar x = 1;", allowMutations: false);
        Assert.Contains(violations, v => v.Contains("using System.Xml"));
    }

    [Fact]
    public void Allows_tekla_usings()
    {
        Assert.Empty(ScriptPolicy.Validate(
            "using Tekla.Structures.Model;\nusing System.Linq;\nvar x = 1;\nx", allowMutations: false));
    }

    [Fact]
    public void Allows_tekla_assembly_and_task_type_names()
    {
        Assert.Empty(ScriptPolicy.Validate(
            "var a = new Tekla.Structures.Model.Assembly();\n" +
            "var t = new Tekla.Structures.Model.Task();\n" +
            "new { a, t }",
            allowMutations: false));
    }

    [Fact]
    public void Bans_mutations_by_default_with_actionable_message()
    {
        var violations = ScriptPolicy.Validate("var b = new Beam(); b.Insert();", allowMutations: false);
        var v = Assert.Single(violations);
        Assert.Contains("Insert", v);
        Assert.Contains("allowMutations", v);
        // The message must route the agent through user confirmation, not around it.
        Assert.Contains("go-ahead", v);
    }

    [Fact]
    public void Allows_mutations_when_flag_set()
    {
        Assert.Empty(ScriptPolicy.Validate(
            "var b = new Beam(); b.Insert(); new Model().CommitChanges();", allowMutations: true));
    }

    [Theory]
    [InlineData("var parts = \"a,b,c\".Split(',');\nparts.Length")]
    [InlineData("var parts = line.Split(new[] { ';' });\nparts")]
    public void String_split_is_not_a_mutation(string code)
    {
        // Field report: the bare "Split" entry only ever fired on string.Split, forcing scripts
        // to hand-roll a tokenizer. Operation.Split is still caught by the "Operation" token.
        Assert.Empty(ScriptPolicy.Validate(code, allowMutations: false));
    }

    [Fact]
    public void Operation_split_is_still_a_mutation()
    {
        Assert.NotEmpty(ScriptPolicy.Validate("Operation.Split(beam, point);", allowMutations: false));
    }

    [Theory]
    // Issue #23: the exact field script, rejected by v0.8.x as mutating.
    [InlineData("return Tekla.Structures.Model.Operations.Operation.IsNumberingUpToDateAll();")]
    [InlineData("Operation.IsNumberingUpToDateAll()")]
    [InlineData("var ok = Operation.IsNumberingUpToDate(part);\nok")]
    [InlineData("Operation.IsNumberingAllowed()")]
    public void Numbering_status_queries_are_read_only(string code)
    {
        var analysis = ScriptPolicy.Analyze(code, allowMutations: false);
        Assert.Empty(analysis.Violations);
        Assert.DoesNotContain("Operation", analysis.MutatingMembers);
    }

    [Theory]
    [InlineData("Operation.RunMacro(\"x.cs\");")]
    [InlineData("Operation.IsNumberingUpToDateAll(); Operation.Split(beam, point);")]
    [InlineData("Func<bool> f = Operation.IsNumberingUpToDateAll;\nf()")] // a method group
    [InlineData("using Op = Tekla.Structures.Model.Operations.Operation;\nOp.IsNumberingUpToDateAll()")]
    [InlineData("using static Tekla.Structures.Model.Operations.Operation;\nIsNumberingUpToDateAll()")]
    public void The_rest_of_operation_stays_gated(string code) =>
        Assert.NotEmpty(ScriptPolicy.Validate(code, allowMutations: false));

    [Fact]
    public void Banned_name_used_as_a_declaration_says_rename_your_declaration()
    {
        var violations = ScriptPolicy.Validate(
            "int Process(int x) => x + 1;\nProcess(1)", allowMutations: false);

        var v = Assert.Single(violations);
        Assert.Contains("reserved capability name", v);
        Assert.Contains("rename", v);
        // Must not accuse the script of reaching for System.Diagnostics.Process.
        Assert.DoesNotContain("no file/network/process", v);
    }

    [Fact]
    public void Banned_name_used_as_a_type_still_gets_the_capability_message()
    {
        var violations = ScriptPolicy.Validate("Process.Start(\"cmd\");", allowMutations: false);
        Assert.Contains(violations, v => v.Contains("no file/network/process"));
    }

    [Fact]
    public void Reports_mutating_members_even_when_allowed()
    {
        var analysis = ScriptPolicy.Analyze(
            "var b = new Beam(); b.Insert(); new Model().CommitChanges();",
            allowMutations: true);

        Assert.Empty(analysis.Violations);
        Assert.Equal(new[] { "CommitChanges", "Insert" }, analysis.MutatingMembers);
    }

    [Theory]
    [InlineData("new DrawingHandler().SaveActiveDrawing();", "SaveActiveDrawing")]
    [InlineData("new DrawingHandler().IssueDrawing(drawing);", "IssueDrawing")]
    [InlineData("handler.CreateDimensionSet(view, points, vector, 10.0);", "CreateDimensionSet")]
    [InlineData("hideable.HideFromDrawing();", "HideFromDrawing")]
    [InlineData("task.AddObjectsToTask(ids);", "AddObjectsToTask")]
    [InlineData("obj.SetUserProperties(strings, doubles, ints);", "SetUserProperties")]
    [InlineData("new ModelHandler().Save(\"\", \"\");", "Save")]
    [InlineData("ModelObjectEnumerator.AutoFetch = false;", "AutoFetch")]
    [InlineData("mark.MergeMarks(other);", "MergeMarks")]
    [InlineData("drawingObject.Scale(2.0);", "Scale")]
    [InlineData("new CatalogHandler().ImportCustomComponentItems(\"C:\\\\x.uel\");", "ImportCustomComponentItems")]
    [InlineData("catalog.ImportShapeItems(path);", "ImportShapeItems")]
    [InlineData("catalog.SaveProfileDatabase();", "SaveProfileDatabase")]
    [InlineData("new ModelHandler().Open(\"C:\\\\Models\\\\Other\");", "Open")]
    [InlineData("handler.Close();", "Close")]
    [InlineData("handler.CreateNewSingleUserModel(\"M\", \"C:\\\\Models\");", "CreateNewSingleUserModel")]
    [InlineData("referenceModel.RefreshFile();", "RefreshFile")]
    public void Detects_drawing_and_model_mutations(string code, string expectedMember)
    {
        var analysis = ScriptPolicy.Analyze(code, allowMutations: false);

        Assert.Contains(expectedMember, analysis.MutatingMembers);
        Assert.Contains(analysis.Violations, v => v.Contains(expectedMember));
    }

    [Fact]
    public void Drawing_namespace_is_not_a_global_import()
    {
        Assert.DoesNotContain("Tekla.Structures.Drawing", ScriptEngine.DefaultImports);
    }

    [Fact]
    public void Does_not_treat_property_reads_as_mutations()
    {
        Assert.Empty(ScriptPolicy.Validate(
            "var scale = view.Attributes.Scale;\n" +
            "var autoFetch = ModelObjectEnumerator.AutoFetch;\n" +
            "new { scale, autoFetch }",
            allowMutations: false));
    }

    [Fact]
    public void Code_hash_is_stable_sha256()
    {
        Assert.Equal(
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            ScriptEngine.ComputeCodeSha256("abc"));
    }

    [Fact]
    public void Rejects_empty_and_oversized_scripts()
    {
        Assert.NotEmpty(ScriptPolicy.Validate("", allowMutations: false));
        Assert.NotEmpty(ScriptPolicy.Validate(new string('x', ScriptPolicy.MaxCodeLength + 1), allowMutations: false));
    }

    [Fact]
    public void Violations_are_deduplicated_and_capped()
    {
        var code = string.Concat(Enumerable.Repeat("File.Exists(\"x\");\n", 50));
        var violations = ScriptPolicy.Validate(code, allowMutations: false);
        Assert.Single(violations); // same message reported once
    }

    [Theory]
    [InlineData("var guids = new System.Collections.Generic.List<string>{\"a\"}; guids.Insert(0, \"b\"); return guids.Count;")]
    [InlineData("var s = \"ac\".Insert(1, \"b\"); return s;")]
    [InlineData("var sb = new System.Text.StringBuilder(\"ac\"); sb.Insert(1, \"b\"); return sb.ToString();")]
    [InlineData("var arr = new[] { 1, 2 }; System.Array.Resize(ref arr, 4); return arr.Length;")]
    [InlineData("var src = new[] { 1, 2 }; var dst = new int[2]; src.CopyTo(dst, 0); return dst[0];")]
    public void Semantic_refinement_drops_harmless_bcl_calls(string code)
    {
        var script = ScriptEngine.Create(code, ScriptEngine.BuildReferences());
        var refined = ScriptPolicy.RefineMutations(script.GetCompilation());
        Assert.Empty(refined);
    }

    [Theory]
    [InlineData("new Beam().Insert();", "Insert")]
    [InlineData("var list = new System.Collections.Generic.List<string>{\"a\"}; list.Insert(0, \"b\"); new Beam().Insert();", "Insert")]
    [InlineData("var rm = new ReferenceModel(); rm.RefreshFile();", "RefreshFile")]
    [InlineData("System.Action Insert = () => { }; Insert();", "Insert")]
    [InlineData("System.ICloneable c = \"x\"; c.Clone();", "Clone")]
    [InlineData("var l = new System.Collections.Generic.List<string>(); l.Insert(0, \"x\"); return ( ;", "Insert")]
    public void Semantic_refinement_keeps_tekla_unresolved_delegate_and_icloneable_calls(string code, string expected)
    {
        var script = ScriptEngine.Create(code, ScriptEngine.BuildReferences());
        var refined = ScriptPolicy.RefineMutations(script.GetCompilation());
        Assert.Contains(expected, refined);
    }
}
