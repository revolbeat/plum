using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using NUnit.Framework;
using Revolbeat.Plum.Core;
using Revolbeat.Plum.SourceGenerator;

namespace Plum.UnitTests;

public sealed class ClientGenerationTests
{
    private const string Contracts = """
        using Revolbeat.Plum.Core;
        namespace Demo;
        public interface IHost : IPlumHostContractBase { }
        public interface IClient : IPlumClientContractBase<IHost> { }
        """;

    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);
    private static readonly ImmutableArray<MetadataReference> References = CreateReferences();

    [Test]
    public async Task InterfaceTriggerGeneratesPrivateReadOnlyHostWithoutAttributes()
    {
        var result = Generate(
            "public sealed partial class Client : IClient { public IHost Read() => Host; }"
        );
        Assert.That(result.Diagnostics, Is.Empty);
        AssertCompiles(result.Output);
        var client = result.Output.GetTypeByMetadataName("Demo.Client");
        Assert.That(client, Is.Not.Null);
        var host = client.GetMembers("Host").OfType<IPropertySymbol>().Single();
        Assert.Multiple(() =>
        {
            Assert.That(host.DeclaredAccessibility, Is.EqualTo(Accessibility.Private));
            Assert.That(host.SetMethod, Is.Null);
            Assert.That(host.Type.ToDisplayString(), Is.EqualTo("Demo.IHost"));
        });
        // Analyzers receive the compilation after generation; generated members are not collisions.
        Assert.That(await Analyze(result.Output), Is.Empty);
    }

    [Test]
    public void InheritedContractAndAbstractImplementationDiscoverOneConcreteClient()
    {
        var result = Generate(
            """
            public interface IDerived : IClient { }
            public abstract class ClientBase : IDerived { }
            public sealed partial class Client : ClientBase { public IHost Read() => Host; }
            """
        );
        Assert.That(result.Diagnostics, Is.Empty);
        Assert.That(result.GeneratedCount, Is.EqualTo(1));
        AssertCompiles(result.Output);
    }

    [Test]
    public void HostImplementationsDoNotTriggerClientGeneration()
    {
        var result = Generate(
            "public sealed class Host : IHost { } public sealed class Unrelated { }"
        );
        Assert.That(result.Diagnostics, Is.Empty);
        Assert.That(result.GeneratedCount, Is.Zero);
        AssertCompiles(result.Output);
    }

    [TestCase("public sealed class Client : IClient { }", "partial")]
    [TestCase(
        "public sealed partial class Client : IClient { public IHost? Host { get; } }",
        "reserved"
    )]
    [TestCase(
        "public sealed partial class A : IClient { } public sealed partial class B : IClient { }",
        "only one"
    )]
    [TestCase(
        "public interface ISecondHost : IPlumHostContractBase { } public interface ISecond : IPlumClientContractBase<ISecondHost> { } public sealed partial class Client : IClient, ISecond { }",
        "exactly one host"
    )]
    [TestCase(
        "public sealed partial class Client : IPlumClientContractBase { }",
        "exactly one host"
    )]
    [TestCase(
        "public sealed partial class Client(IHost host) : IClient { }",
        "constructor parameter"
    )]
    [TestCase(
        "public interface ISecond : IPlumClientContractBase<IHost> { } public sealed partial class Client : IClient, ISecond { }",
        "one non-generic exported"
    )]
    [TestCase("public sealed partial class Client<T> : IClient { }", "non-generic")]
    [TestCase(
        "public class Outer { public sealed partial class Client : IClient { } }",
        "top-level"
    )]
    [TestCase("public partial struct Client : IClient { }", "class")]
    [TestCase("file sealed partial class Client : IClient { }", "file-local")]
    public async Task InvalidClientReportsPlum008FromAnalyzerAndGenerator(
        string source,
        string message
    )
    {
        var input = Compile(source);
        var result = Generate(input);
        Assert.That(result.GeneratedCount, Is.Zero);
        AssertDiagnostics(result.Diagnostics, message);
        AssertDiagnostics(await Analyze(input), message);
    }

    [Test]
    public async Task ReservedBootstrapIsDiagnosedBeforeGeneratingMembers()
    {
        var input = Compile("public sealed partial class Client : IClient { }")
            .AddSyntaxTrees(
                CSharpSyntaxTree.ParseText(
                    "namespace Revolbeat.Plum.Generated { public static class PlumBootstrap { } }",
                    ParseOptions
                )
            );
        AssertCompiles(input);
        var result = Generate(input);
        Assert.That(result.GeneratedCount, Is.Zero);
        AssertDiagnostics(result.Diagnostics, "reserved");
        AssertDiagnostics(await Analyze(input), "reserved");
    }

    [Test]
    public void GeneratedHostRequiresBindingAndRejectsNullAndRebinding()
    {
        var result = Generate(
            """
            public sealed class HostImplementation : IHost { }
            public sealed partial class Client : IClient
            {
                public IHost Read() => Host;
                public void Bind(IHost host) => __PlumBindHost(host);
            }
            public static class Probe
            {
                public static string Run()
                {
                    var client = new Client();
                    string observed = "";
                    try { client.Read(); } catch (System.InvalidOperationException) { observed += "unbound;"; }
                    try { client.Bind(null!); } catch (System.ArgumentNullException) { observed += "null;"; }
                    var host = new HostImplementation();
                    client.Bind(host);
                    if (object.ReferenceEquals(host, client.Read())) observed += "bound;";
                    try { client.Bind(new HostImplementation()); }
                    catch (System.InvalidOperationException) { observed += "rebind;"; }
                    if (object.ReferenceEquals(host, client.Read())) observed += "preserved";
                    return observed;
                }
            }
            """
        );
        AssertCompiles(result.Output);
        using var binary = new MemoryStream();
        var emitted = result.Output.Emit(binary);
        Assert.That(
            emitted.Success,
            Is.True,
            string.Join(Environment.NewLine, emitted.Diagnostics)
        );
        binary.Position = 0;
        var context = new AssemblyLoadContext("PlumGeneratedClientTest", isCollectible: true);
        try
        {
            var assembly = context.LoadFromStream(binary);
            var method = assembly
                .GetType("Demo.Probe")
                ?.GetMethod("Run", BindingFlags.Public | BindingFlags.Static);
            Assert.That(method, Is.Not.Null);
            Assert.That(
                method.Invoke(null, null),
                Is.EqualTo("unbound;null;bound;rebind;preserved")
            );
        }
        finally
        {
            context.Unload();
        }
    }

    private static void AssertDiagnostics(IEnumerable<Diagnostic> diagnostics, string message)
    {
        var items = diagnostics.ToArray();
        Assert.That(items, Is.Not.Empty);
        foreach (var diagnostic in items)
        {
            Assert.That(diagnostic.Id, Is.EqualTo("PLUM008"));
            Assert.That(diagnostic.GetMessage(), Does.Contain(message));
            Assert.That(diagnostic.Severity, Is.EqualTo(DiagnosticSeverity.Error));
        }
    }

    private static void AssertCompiles(Compilation compilation) =>
        Assert.That(
            compilation.GetDiagnostics().Where(item => item.Severity == DiagnosticSeverity.Error),
            Is.Empty
        );

    private static Task<ImmutableArray<Diagnostic>> Analyze(Compilation compilation) =>
        compilation.WithAnalyzers([new PlumClientAnalyzer()]).GetAnalyzerDiagnosticsAsync();

    private static CSharpCompilation Compile(string source) =>
        CSharpCompilation.Create(
            "GeneratedClient_" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(Contracts + Environment.NewLine + source, ParseOptions)],
            References,
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable
            )
        );

    private static (
        Compilation Output,
        ImmutableArray<Diagnostic> Diagnostics,
        int GeneratedCount
    ) Generate(string source) => Generate(Compile(source));

    private static (
        Compilation Output,
        ImmutableArray<Diagnostic> Diagnostics,
        int GeneratedCount
    ) Generate(Compilation input)
    {
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new PlumClientGenerator().AsSourceGenerator()],
            parseOptions: ParseOptions
        );
        driver = driver.RunGeneratorsAndUpdateCompilation(
            input,
            out var output,
            out var diagnostics
        );
        return (output, diagnostics, driver.GetRunResult().GeneratedTrees.Length);
    }

    private static ImmutableArray<MetadataReference> CreateReferences()
    {
        var platform =
            AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string
            ?? throw new InvalidOperationException(
                "The test runtime must supply platform assemblies."
            );
        return platform
            .Split(Path.PathSeparator)
            .Append(typeof(IPlumHostContractBase).Assembly.Location)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToImmutableArray();
    }
}
