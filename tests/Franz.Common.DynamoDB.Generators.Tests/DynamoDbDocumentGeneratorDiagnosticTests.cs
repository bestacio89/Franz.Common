using System;
using System.IO;
using System.Linq;
using FluentAssertions;
using Franz.Common.DynamoDB.Documents;
using Franz.Common.DynamoDB.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Franz.Common.DynamoDB.Generators.Tests;

public sealed class DynamoDbDocumentGeneratorDiagnosticTests
{
    [Fact]
    public void ReportsUnsupportedCollectionTypeInsteadOfSilentlyIgnoringIt()
    {
        const string source = """
            using System.Collections.Generic;
            using Franz.Common.DynamoDB.Documents;

            [DynamoDbDocument]
            public sealed class UnsupportedDocument
            {
                public UnsupportedDocument() { }
                public Queue<string> Values { get; set; } = new();
            }
            """;

        var diagnostics = RunGenerator(source);

        diagnostics.Should().Contain(diagnostic => diagnostic.Id == "FRZDDB004");
    }

    [Fact]
    public void ReportsDuplicatePersistedAttributeNames()
    {
        const string source = """
            using Franz.Common.DynamoDB.Documents;

            [DynamoDbDocument]
            public sealed class DuplicateNameDocument
            {
                public DuplicateNameDocument() { }
                [DynamoDbPropertyName("same")] public string First { get; set; } = string.Empty;
                [DynamoDbPropertyName("same")] public string Second { get; set; } = string.Empty;
            }
            """;

        var diagnostics = RunGenerator(source);

        diagnostics.Should().Contain(diagnostic => diagnostic.Id == "FRZDDB003");
    }

    [Fact]
    public void ReportsAmbiguousConstructorBinding()
    {
        const string source = """
            using Franz.Common.DynamoDB.Documents;

            [DynamoDbDocument]
            public sealed class AmbiguousDocument
            {
                public AmbiguousDocument(string name) => Name = name;
                public AmbiguousDocument(int count) => Count = count;
                public string Name { get; }
                public int Count { get; }
            }
            """;

        var diagnostics = RunGenerator(source);

        diagnostics.Should().Contain(diagnostic => diagnostic.Id == "FRZDDB005");
    }

    [Fact]
    public void ReportsRecursiveNestedDocumentGraphs()
    {
        const string source = """
            using Franz.Common.DynamoDB.Documents;
            [DynamoDbDocument]
            public sealed class RecursiveDocument
            {
                public RecursiveDocument() { }
                public RecursiveDocument? Parent { get; set; }
            }
            """;
        var diagnostics = RunGenerator(source);
        diagnostics.Should().Contain(diagnostic => diagnostic.Id == "FRZDDB010");
    }

    [Fact]
    public void ReportsInvalidSetCollectionShape()
    {
        const string source = """
            using System.Collections.Generic;
            using Franz.Common.DynamoDB.Documents;
            [DynamoDbDocument]
            public sealed class InvalidSetDocument
            {
                public InvalidSetDocument() { }
                [DynamoDbSet] public List<string> Values { get; set; } = new();
            }
            """;
        var diagnostics = RunGenerator(source);
        diagnostics.Should().Contain(diagnostic => diagnostic.Id == "FRZDDB009");
    }

    [Fact]
    public void ReportsUnsupportedSetElementType()
    {
        const string source = """
            using System.Collections.Generic;
            using Franz.Common.DynamoDB.Documents;
            [DynamoDbDocument]
            public sealed class InvalidSetElementDocument
            {
                public InvalidSetElementDocument() { }
                [DynamoDbSet] public HashSet<bool> Values { get; set; } = new();
            }
            """;
        var diagnostics = RunGenerator(source);
        diagnostics.Should().Contain(diagnostic => diagnostic.Id == "FRZDDB011");
    }

    [Fact]
    public void ReportsDuplicatePolymorphicDiscriminatorValues()
    {
        const string source = """
            using Franz.Common.DynamoDB.Documents;
            [DynamoDbPolymorphicDocument("kind")]
            [DynamoDbDerivedType(typeof(Card), "payment")]
            [DynamoDbDerivedType(typeof(Transfer), "payment")]
            public interface IPayment { }
            [DynamoDbDocument] public sealed class Card : IPayment { public Card() { } }
            [DynamoDbDocument] public sealed class Transfer : IPayment { public Transfer() { } }
            """;
        var diagnostics = RunGenerator(source);
        diagnostics.Should().Contain(diagnostic => diagnostic.Id == "FRZDDB014");
    }

    [Fact]
    public void ReportsDerivedTypesThatDoNotImplementThePolymorphicInterface()
    {
        const string source = """
            using Franz.Common.DynamoDB.Documents;
            [DynamoDbPolymorphicDocument("kind")]
            [DynamoDbDerivedType(typeof(Unrelated), "unrelated")]
            public interface IPayment { }
            [DynamoDbDocument] public sealed class Unrelated { public Unrelated() { } }
            """;
        var diagnostics = RunGenerator(source);
        diagnostics.Should().Contain(diagnostic => diagnostic.Id == "FRZDDB013");
    }

    [Fact]
    public void ReportsPolymorphicDiscriminatorPropertyCollisions()
    {
        const string source = """
            using Franz.Common.DynamoDB.Documents;
            [DynamoDbPolymorphicDocument("Kind")]
            [DynamoDbDerivedType(typeof(Card), "card")]
            public interface IPayment { }
            [DynamoDbDocument]
            public sealed class Card : IPayment
            {
                public Card() { }
                public string Kind { get; set; } = string.Empty;
            }
            """;
        var diagnostics = RunGenerator(source);
        diagnostics.Should().Contain(diagnostic => diagnostic.Id == "FRZDDB015");
    }

    [Fact]
    public void ReportsAbstractDocumentTargets()
    {
        const string source = """
            using Franz.Common.DynamoDB.Documents;
            [DynamoDbDocument]
            public abstract class AbstractDocument
            {
                protected AbstractDocument() { }
                public string Name { get; set; } = string.Empty;
            }
            """;
        var diagnostics = RunGenerator(source);
        diagnostics.Should().Contain(diagnostic => diagnostic.Id == "FRZDDB001");
    }

    [Fact]
    public void ReportsPublicInstanceFieldsInsteadOfSilentlyIgnoringThem()
    {
        const string source = """
            using Franz.Common.DynamoDB.Documents;
            [DynamoDbDocument]
            public sealed class PublicFieldDocument
            {
                public PublicFieldDocument() { }
                public string Name = string.Empty;
            }
            """;
        var diagnostics = RunGenerator(source);
        diagnostics.Should().Contain(diagnostic => diagnostic.Id == "FRZDDB017");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("__franz_version")]
    public void ReportsInvalidPersistedAttributeNames(string persistedName)
    {
        var source = $$"""
            using Franz.Common.DynamoDB.Documents;
            [DynamoDbDocument]
            public sealed class InvalidAttributeNameDocument
            {
                public InvalidAttributeNameDocument() { }
                [DynamoDbPropertyName("{{persistedName}}")]
                public string Name { get; set; } = string.Empty;
            }
            """;
        var diagnostics = RunGenerator(source);
        diagnostics.Should().Contain(diagnostic => diagnostic.Id == "FRZDDB016");
    }

    private static Diagnostic[] RunGenerator(string source)
    {
        var platformAssemblies = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!;
        var references = platformAssemblies
            .Split(Path.PathSeparator)
            .Select(static path => MetadataReference.CreateFromFile(path))
            .Append(MetadataReference.CreateFromFile(typeof(DynamoDbDocumentAttribute).Assembly.Location));

        var compilation = CSharpCompilation.Create(
            assemblyName: "DynamoDbGeneratorDiagnosticProbe",
            syntaxTrees: new[] { CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview)) },
            references: references,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary).WithNullableContextOptions(NullableContextOptions.Enable));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            new DynamoDbDocumentGenerator().AsSourceGenerator());

        driver = driver.RunGenerators(compilation);
        return driver.GetRunResult().Diagnostics.ToArray();
    }
}
