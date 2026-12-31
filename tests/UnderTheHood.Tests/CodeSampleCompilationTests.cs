using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace UnderTheHood.Tests;

/// <summary>
/// Compiles every lesson's C# sample as a console program, so code shown to learners is checked by the real
/// compiler. Samples use C# 13 (the .NET 9 default) with implicit usings and nullable reference types on.
/// </summary>
public class CodeSampleCompilationTests
{
    private static readonly Lazy<MetadataReference[]> References = new(() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p).StartsWith("System.", StringComparison.Ordinal) ||
                        // SocketException is a Win32Exception, and that one lives in an assembly of its own
                        Path.GetFileName(p) is "mscorlib.dll" or "netstandard.dll" or "Microsoft.Win32.Primitives.dll")
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToArray());

    private const string ImplicitUsings = """
        global using System;
        global using System.Collections.Generic;
        global using System.IO;
        global using System.Linq;
        global using System.Net.Http;
        global using System.Threading;
        global using System.Threading.Tasks;
        """;

    public static TheoryData<string> AvailableLessonIds() => ContentValidationTests.AvailableLessonIds();

    [Theory]
    [MemberData(nameof(AvailableLessonIds))]
    public async Task Code_sample_compiles(string id)
    {
        var lesson = (await TestContent.CreateService().GetLessonAsync(id))!;
        if (!lesson.WrapUp.CodeStandalone)
        {
            return;
        }

        var options = new CSharpParseOptions(LanguageVersion.CSharp13);
        var sample = CSharpSyntaxTree.ParseText(lesson.WrapUp.Code, options, path: $"{id}.cs");

        // Samples with top-level statements are programs; the rest are class libraries.
        var isProgram = sample.GetRoot().DescendantNodes()
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.GlobalStatementSyntax>().Any();

        var compilation = CSharpCompilation.Create(
            $"Sample_{id.Replace('-', '_')}",
            [
                CSharpSyntaxTree.ParseText(ImplicitUsings, options),
                sample,
            ],
            References.Value,
            new CSharpCompilationOptions(
                isProgram ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable,
                allowUnsafe: false));

        var errors = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.ToString())
            .ToList();

        Assert.True(errors.Count == 0, $"{id}: the code sample does not compile:\n{string.Join('\n', errors)}");
    }
}
