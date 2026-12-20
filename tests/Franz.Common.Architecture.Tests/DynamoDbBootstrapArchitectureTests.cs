using System.Xml.Linq;
using FluentAssertions;

namespace Franz.Common.Architecture.Tests;

public sealed class DynamoDbBootstrapArchitectureTests
{
  [Fact]
  public void Http_database_bootstrap_may_depend_on_DynamoDb_provider()
  {
    var repositoryRoot = FindRepositoryRoot();
    var httpProject = XDocument.Load(Path.Combine(
      repositoryRoot,
      "sources",
      "Franz.Common.Http.EntityFramework",
      "Franz.Common.Http.EntityFramework.csproj"));

    var references = httpProject
      .Descendants()
      .Where(element => element.Name.LocalName == "ProjectReference")
      .Select(element => (string?)element.Attribute("Include"))
      .Where(include => !string.IsNullOrWhiteSpace(include))
      .Select(include => Path.GetFileNameWithoutExtension(include!.Replace('\\', '/')))
      .ToHashSet(StringComparer.Ordinal);

    references.Should().Contain("Franz.Common.DynamoDB");
  }

  [Fact]
  public void DynamoDb_provider_must_not_depend_on_http_or_EF_bootstrap()
  {
    var repositoryRoot = FindRepositoryRoot();
    var dynamoProject = XDocument.Load(Path.Combine(
      repositoryRoot,
      "sources",
      "Franz.Common.DynamoDB",
      "Franz.Common.DynamoDB.csproj"));

    var references = dynamoProject
      .Descendants()
      .Where(element => element.Name.LocalName is "ProjectReference" or "PackageReference")
      .Select(element => (string?)element.Attribute("Include"))
      .Where(include => !string.IsNullOrWhiteSpace(include))
      .Select(include => include!.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
        ? Path.GetFileNameWithoutExtension(include)
        : include)
      .ToArray();

    references.Should().NotContain(reference =>
      reference!.StartsWith("Franz.Common.Http", StringComparison.Ordinal)
      || reference.StartsWith("Franz.Common.EntityFramework", StringComparison.Ordinal)
      || reference.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));
  }

  [Fact]
  public void DynamoDb_registration_path_must_not_apply_relational_http_behaviors()
  {
    var repositoryRoot = FindRepositoryRoot();
    var sourcePath = Path.Combine(
      repositoryRoot,
      "sources",
      "Franz.Common.Http.EntityFramework",
      "Extensions",
      "ServiceCollectionExtensions.cs");
    var source = File.ReadAllText(sourcePath);
    var methodStart = source.IndexOf("public static IServiceCollection AddDynamoDbDatabase(", StringComparison.Ordinal);
    methodStart.Should().BeGreaterThanOrEqualTo(0);

    var methodEnd = source.IndexOf("\n  }", methodStart, StringComparison.Ordinal);
    methodEnd.Should().BeGreaterThan(methodStart);

    var method = source[methodStart..methodEnd];
    method.Should().Contain("AddFranzDynamoDb(config)");
    method.Should().NotContain("AddDatabaseTransactionPerHttpCall");
    method.Should().NotContain("AddEntityRepositories");
    method.Should().NotContain("AddBehaviors");
  }

  private static string FindRepositoryRoot()
  {
    var current = new DirectoryInfo(AppContext.BaseDirectory);
    while (current is not null)
    {
      if (File.Exists(Path.Combine(current.FullName, "Franz.Common.slnx")))
        return current.FullName;

      current = current.Parent;
    }

    throw new DirectoryNotFoundException(
      $"Could not locate Franz.Common.slnx above '{AppContext.BaseDirectory}'.");
  }
}