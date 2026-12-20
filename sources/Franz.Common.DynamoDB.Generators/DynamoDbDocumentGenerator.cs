using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Franz.Common.DynamoDB.Generators;

[Generator]
public sealed class DynamoDbDocumentGenerator : IIncrementalGenerator
{
    private const string DocumentAttribute = "Franz.Common.DynamoDB.Documents.DynamoDbDocumentAttribute";
    private const string PropertyNameAttribute = "Franz.Common.DynamoDB.Documents.DynamoDbPropertyNameAttribute";
    private const string IgnoreAttribute = "Franz.Common.DynamoDB.Documents.DynamoDbIgnoreAttribute";
    private const string RequiredAttribute = "Franz.Common.DynamoDB.Documents.DynamoDbRequiredAttribute";
    private const string ConverterAttribute = "Franz.Common.DynamoDB.Documents.DynamoDbConverterAttribute";
    private const string SetAttribute = "Franz.Common.DynamoDB.Documents.DynamoDbSetAttribute";
    private const string PolymorphicDocumentAttribute = "Franz.Common.DynamoDB.Documents.DynamoDbPolymorphicDocumentAttribute";
    private const string DerivedTypeAttribute = "Franz.Common.DynamoDB.Documents.DynamoDbDerivedTypeAttribute";

    private static readonly DiagnosticDescriptor InvalidTarget = new(
        "FRZDDB001", "Invalid DynamoDB document target",
        "DynamoDB document '{0}' must be a concrete, non-static, non-generic, top-level public class or record",
        "DynamoDB.Serialization", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor UnsupportedMember = new(
        "FRZDDB002", "Unsupported inherited DynamoDB document shape",
        "Document '{0}' inherits members from '{1}', which is not supported by this generator checkpoint",
        "DynamoDB.Serialization", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor DuplicateName = new(
        "FRZDDB003", "Duplicate DynamoDB attribute name",
        "More than one persisted property maps to DynamoDB attribute '{0}'",
        "DynamoDB.Serialization", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor UnsupportedType = new(
        "FRZDDB004", "Unsupported DynamoDB property type",
        "Property '{0}' uses unsupported type '{1}'. Add a supported converter or use a supported scalar type.",
        "DynamoDB.Serialization", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor AmbiguousConstructor = new(
        "FRZDDB005", "Ambiguous DynamoDB constructor",
        "Document '{0}' has more than one eligible public constructor",
        "DynamoDB.Serialization", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor MissingConstructor = new(
        "FRZDDB006", "Missing DynamoDB constructor",
        "Document '{0}' must expose a public parameterless constructor or exactly one public constructor whose parameters bind to persisted properties",
        "DynamoDB.Serialization", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor InvalidConverter = new(
        "FRZDDB007", "Invalid DynamoDB value converter",
        "Converter '{0}' must be a concrete accessible type implementing IDynamoDbValueConverter<{1}> and have a public parameterless constructor",
        "DynamoDB.Serialization", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor InaccessibleMember = new(
        "FRZDDB008", "Inaccessible DynamoDB document member",
        "Persisted property '{0}' must be public, non-static, non-indexed, readable and writable or constructor-bound",
        "DynamoDB.Serialization", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor RecursiveDocumentGraph = new(
        "FRZDDB010", "Recursive DynamoDB document graph",
        "Document '{0}' participates in a recursive nested document graph, which is not supported",
        "DynamoDB.Serialization", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor InvalidSetMetadata = new(
        "FRZDDB009", "Invalid DynamoDB set metadata",
        "Property '{0}' declares DynamoDbSet but must use HashSet<T>, ISet<T>, or IReadOnlySet<T> with supported non-nullable elements",
        "DynamoDB.Serialization", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor InvalidPersistedName = new(
        "FRZDDB016", "Invalid DynamoDB persisted attribute name",
        "Property '{0}' maps to an empty, whitespace-only, or provider-reserved DynamoDB attribute name '{1}'",
        "DynamoDB.Serialization", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor UnsupportedPublicField = new(
        "FRZDDB017", "Unsupported public DynamoDB document field",
        "Public instance field '{0}' is not persisted by the DynamoDB generator; use a public property for persisted document members",
        "DynamoDB.Serialization", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor UnsupportedSetElement = new(
        "FRZDDB011", "Unsupported DynamoDB set element",
        "Property '{0}' uses unsupported DynamoDB set element type '{1}'. Sets support strings, enums, numeric scalars, and byte arrays.",
        "DynamoDB.Serialization", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor InvalidPolymorphicInterface = new(
        "FRZDDB012", "Invalid polymorphic DynamoDB interface",
        "Polymorphic DynamoDB interface '{0}' must be a public, top-level, non-generic interface with a non-empty discriminator attribute name and at least one derived type.",
        "DynamoDB.Serialization", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor InvalidDerivedType = new(
        "FRZDDB013", "Invalid polymorphic DynamoDB derived type",
        "Derived type '{0}' must be a public, top-level, sealed, non-abstract, non-generic DynamoDbDocument class implementing '{1}'.",
        "DynamoDB.Serialization", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor DuplicateDiscriminator = new(
        "FRZDDB014", "Duplicate DynamoDB polymorphic discriminator",
        "Polymorphic interface '{0}' declares duplicate or empty discriminator value '{1}'.",
        "DynamoDB.Serialization", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor DiscriminatorCollision = new(
        "FRZDDB015", "DynamoDB discriminator attribute collision",
        "Discriminator attribute '{0}' collides with a persisted property or provider-reserved attribute on derived document '{1}'.",
        "DynamoDB.Serialization", DiagnosticSeverity.Error, true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var documents = context.SyntaxProvider.ForAttributeWithMetadataName(
            DocumentAttribute,
            static (node, _) => node is ClassDeclarationSyntax or RecordDeclarationSyntax,
            static (syntaxContext, _) => (INamedTypeSymbol)syntaxContext.TargetSymbol);

        context.RegisterSourceOutput(documents, static (productionContext, symbol) =>
            Generate(productionContext, symbol));

        var polymorphicDocuments = context.SyntaxProvider.ForAttributeWithMetadataName(
            PolymorphicDocumentAttribute,
            static (node, _) => node is InterfaceDeclarationSyntax,
            static (syntaxContext, _) => (INamedTypeSymbol)syntaxContext.TargetSymbol);

        context.RegisterSourceOutput(polymorphicDocuments, static (productionContext, symbol) =>
            GeneratePolymorphic(productionContext, symbol));
    }

    private static void Generate(SourceProductionContext context, INamedTypeSymbol symbol)
    {
        if (symbol.IsStatic || symbol.IsAbstract || symbol.IsGenericType || symbol.ContainingType is not null
            || symbol.TypeKind != TypeKind.Class || symbol.DeclaredAccessibility != Accessibility.Public)
        {
            context.ReportDiagnostic(Diagnostic.Create(InvalidTarget, symbol.Locations.FirstOrDefault(), symbol.ToDisplayString()));
            return;
        }

        if (ContainsRecursiveDocumentGraph(symbol))
        {
            context.ReportDiagnostic(Diagnostic.Create(RecursiveDocumentGraph, symbol.Locations.FirstOrDefault(), symbol.ToDisplayString()));
            return;
        }

        if (symbol.BaseType is not null && symbol.BaseType.SpecialType != SpecialType.System_Object)
        {
            context.ReportDiagnostic(Diagnostic.Create(UnsupportedMember, symbol.Locations.FirstOrDefault(),
                symbol.ToDisplayString(), symbol.BaseType.ToDisplayString()));
            return;
        }

        var properties = new List<PropertyModel>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var hasErrors = false;

        foreach (var field in symbol.GetMembers().OfType<IFieldSymbol>()
            .Where(field => field.DeclaredAccessibility == Accessibility.Public
                && !field.IsStatic && !field.IsConst && !field.IsImplicitlyDeclared))
        {
            context.ReportDiagnostic(Diagnostic.Create(UnsupportedPublicField,
                field.Locations.FirstOrDefault(), field.Name));
            hasErrors = true;
        }
        foreach (var property in symbol.GetMembers().OfType<IPropertySymbol>())
        {
            if (HasAttribute(property, IgnoreAttribute))
                continue;

            if (property.IsStatic || property.IsIndexer || property.DeclaredAccessibility != Accessibility.Public
                || property.GetMethod?.DeclaredAccessibility != Accessibility.Public)
            {
                context.ReportDiagnostic(Diagnostic.Create(InaccessibleMember, property.Locations.FirstOrDefault(), property.Name));
                hasErrors = true;
                continue;
            }

            var persistedName = GetStringArgument(property, PropertyNameAttribute) ?? property.Name;
            if (string.IsNullOrWhiteSpace(persistedName)
                || string.Equals(persistedName, "__franz_version", StringComparison.Ordinal))
            {
                context.ReportDiagnostic(Diagnostic.Create(InvalidPersistedName,
                    property.Locations.FirstOrDefault(), property.Name, persistedName));
                hasErrors = true;
                continue;
            }

            if (!names.Add(persistedName))
            {
                context.ReportDiagnostic(Diagnostic.Create(DuplicateName, property.Locations.FirstOrDefault(), persistedName));
                hasErrors = true;
                continue;
            }

            var isSet = HasAttribute(property, SetAttribute);
            ITypeSymbol? setElementType = null;
            if (isSet && !TryGetSetShape(property.Type, out setElementType))
            {
                context.ReportDiagnostic(Diagnostic.Create(InvalidSetMetadata,
                    property.Locations.FirstOrDefault(), property.Name));
                hasErrors = true;
                continue;
            }

            if (isSet && setElementType is not null && !IsSupportedSetElement(setElementType))
            {
                context.ReportDiagnostic(Diagnostic.Create(UnsupportedSetElement,
                    property.Locations.FirstOrDefault(), property.Name, setElementType.ToDisplayString()));
                hasErrors = true;
                continue;
            }

            var converter = GetTypeArgument(property, ConverterAttribute);
            if (isSet && converter is not null)
            {
                context.ReportDiagnostic(Diagnostic.Create(InvalidSetMetadata,
                    property.Locations.FirstOrDefault(), property.Name));
                hasErrors = true;
                continue;
            }

            if (converter is not null && !IsValidConverter(converter, property.Type))
            {
                context.ReportDiagnostic(Diagnostic.Create(InvalidConverter, property.Locations.FirstOrDefault(),
                    converter.ToDisplayString(), property.Type.ToDisplayString()));
                hasErrors = true;
                continue;
            }

            if (converter is null && !isSet && !IsSupported(property.Type))
            {
                context.ReportDiagnostic(Diagnostic.Create(UnsupportedType, property.Locations.FirstOrDefault(),
                    property.Name, property.Type.ToDisplayString()));
                hasErrors = true;
                continue;
            }

            properties.Add(new PropertyModel(property, persistedName, HasAttribute(property, RequiredAttribute), converter, isSet));
        }

        if (context.CancellationToken.IsCancellationRequested)
            return;

        var constructors = symbol.InstanceConstructors
            .Where(ctor => ctor.DeclaredAccessibility == Accessibility.Public && !ctor.IsStatic)
            .ToArray();
        var parameterless = constructors.FirstOrDefault(ctor => ctor.Parameters.Length == 0);
        var eligible = constructors.Where(ctor => ctor.Parameters.Length > 0
            && ctor.Parameters.All(parameter => properties.Any(property =>
                string.Equals(property.Symbol.Name, parameter.Name, StringComparison.OrdinalIgnoreCase)
                && SymbolEqualityComparer.Default.Equals(property.Symbol.Type, parameter.Type)))).ToArray();

        IMethodSymbol? selectedConstructor = parameterless;
        if (parameterless is null)
        {
            if (eligible.Length > 1)
            {
                context.ReportDiagnostic(Diagnostic.Create(AmbiguousConstructor, symbol.Locations.FirstOrDefault(), symbol.Name));
                return;
            }

            if (eligible.Length == 1)
                selectedConstructor = eligible[0];
        }
        else if (eligible.Length > 0)
        {
            context.ReportDiagnostic(Diagnostic.Create(AmbiguousConstructor, symbol.Locations.FirstOrDefault(), symbol.Name));
            return;
        }

        if (selectedConstructor is null)
        {
            context.ReportDiagnostic(Diagnostic.Create(MissingConstructor, symbol.Locations.FirstOrDefault(), symbol.Name));
            return;
        }

        var constructorProperties = new HashSet<PropertyModel>(
            selectedConstructor.Parameters.Select(parameter => properties.First(property =>
                string.Equals(property.Symbol.Name, parameter.Name, StringComparison.OrdinalIgnoreCase))));

        foreach (var property in properties)
        {
            if (!constructorProperties.Contains(property)
                && (property.Symbol.SetMethod is null || property.Symbol.SetMethod.DeclaredAccessibility != Accessibility.Public))
            {
                context.ReportDiagnostic(Diagnostic.Create(InaccessibleMember, property.Symbol.Locations.FirstOrDefault(), property.Symbol.Name));
                return;
            }
        }

        if (hasErrors)
            return;

        var source = Emit(symbol, properties, selectedConstructor, constructorProperties);
        context.AddSource(Safe(symbol.ToDisplayString()) + ".DynamoDbSerializer.g.cs", SourceText.From(source, Encoding.UTF8));
    }

    private static void GeneratePolymorphic(SourceProductionContext context, INamedTypeSymbol symbol)
    {
        var discriminatorAttribute = symbol.GetAttributes()
            .FirstOrDefault(attribute => attribute.AttributeClass?.ToDisplayString() == PolymorphicDocumentAttribute);
        var discriminatorName = discriminatorAttribute?.ConstructorArguments.FirstOrDefault().Value as string;
        var derivedAttributes = symbol.GetAttributes()
            .Where(attribute => attribute.AttributeClass?.ToDisplayString() == DerivedTypeAttribute)
            .ToArray();

        if (symbol.TypeKind != TypeKind.Interface || symbol.DeclaredAccessibility != Accessibility.Public
            || symbol.ContainingType is not null || symbol.IsGenericType
            || string.IsNullOrWhiteSpace(discriminatorName) || derivedAttributes.Length == 0)
        {
            context.ReportDiagnostic(Diagnostic.Create(InvalidPolymorphicInterface,
                symbol.Locations.FirstOrDefault(), symbol.ToDisplayString()));
            return;
        }

        var derivedTypes = new List<(INamedTypeSymbol Type, string Discriminator)>();
        var derivedSymbols = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        var discriminators = new HashSet<string>(StringComparer.Ordinal);
        var invalid = false;
        foreach (var attribute in derivedAttributes)
        {
            var derivedType = attribute.ConstructorArguments.Length > 0
                ? attribute.ConstructorArguments[0].Value as INamedTypeSymbol
                : null;
            var discriminator = attribute.ConstructorArguments.Length > 1
                ? attribute.ConstructorArguments[1].Value as string
                : null;

            if (derivedType is null || derivedType.TypeKind != TypeKind.Class
                || !derivedType.IsSealed || derivedType.IsAbstract || derivedType.IsGenericType
                || derivedType.ContainingType is not null
                || derivedType.BaseType is not null && derivedType.BaseType.SpecialType != SpecialType.System_Object
                || derivedType.DeclaredAccessibility != Accessibility.Public
                || !HasAttribute(derivedType, DocumentAttribute)
                || !derivedType.AllInterfaces.Any(contract => SymbolEqualityComparer.Default.Equals(contract, symbol)))
            {
                context.ReportDiagnostic(Diagnostic.Create(InvalidDerivedType,
                    symbol.Locations.FirstOrDefault(), derivedType?.ToDisplayString() ?? "<unknown>", symbol.ToDisplayString()));
                invalid = true;
                continue;
            }

            if (!derivedSymbols.Add(derivedType))
            {
                context.ReportDiagnostic(Diagnostic.Create(InvalidDerivedType,
                    symbol.Locations.FirstOrDefault(), derivedType.ToDisplayString(), symbol.ToDisplayString()));
                invalid = true;
                continue;
            }

            if (string.IsNullOrWhiteSpace(discriminator) || !discriminators.Add(discriminator))
            {
                context.ReportDiagnostic(Diagnostic.Create(DuplicateDiscriminator,
                    symbol.Locations.FirstOrDefault(), symbol.ToDisplayString(), discriminator ?? "<null>"));
                invalid = true;
                continue;
            }

            var collides = string.Equals(discriminatorName, "__franz_version", StringComparison.Ordinal)
                || derivedType.GetMembers().OfType<IPropertySymbol>()
                    .Where(property => !HasAttribute(property, IgnoreAttribute))
                    .Any(property => string.Equals(
                        GetStringArgument(property, PropertyNameAttribute) ?? property.Name,
                        discriminatorName, StringComparison.Ordinal));
            if (collides)
            {
                context.ReportDiagnostic(Diagnostic.Create(DiscriminatorCollision,
                    symbol.Locations.FirstOrDefault(), discriminatorName, derivedType.ToDisplayString()));
                invalid = true;
                continue;
            }

            derivedTypes.Add((derivedType, discriminator));
        }

        if (invalid || derivedTypes.Count == 0)
            return;

        if (derivedTypes.Any(derived => ContainsRecursiveDocumentGraph(derived.Type)))
        {
            context.ReportDiagnostic(Diagnostic.Create(RecursiveDocumentGraph,
                symbol.Locations.FirstOrDefault(), symbol.ToDisplayString()));
            return;
        }

        var typeName = symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var ns = symbol.ContainingNamespace.IsGlobalNamespace ? null : symbol.ContainingNamespace.ToDisplayString();
        var serializerName = symbol.Name + "DynamoDbDocumentSerializer";
        var builder = new StringBuilder();
        builder.AppendLine("// <auto-generated/>");
        builder.AppendLine("#nullable enable");
        if (ns is not null) builder.Append("namespace ").Append(ns).AppendLine(";");
        builder.Append("public sealed class ").Append(serializerName)
            .Append(" : global::Franz.Common.DynamoDB.Documents.IDynamoDbDocumentSerializer<")
            .Append(typeName).AppendLine(">");
        builder.AppendLine("{");
        foreach (var derived in derivedTypes)
        {
            builder.Append("    private static readonly ").Append(SerializerTypeName(derived.Type)).Append(' ')
                .Append(SerializerFieldName(derived.Type)).Append(" = new();").AppendLine();
        }
        builder.Append("    public global::System.Collections.Generic.Dictionary<string, global::Amazon.DynamoDBv2.Model.AttributeValue> Serialize(")
            .Append(typeName).AppendLine(" value)");
        builder.AppendLine("    {");
        builder.AppendLine("        global::System.ArgumentNullException.ThrowIfNull(value);");
        builder.AppendLine("        var attributes = value switch");
        builder.AppendLine("        {");
        foreach (var derived in derivedTypes)
        {
            builder.Append("            ").Append(derived.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))
                .Append(" typed => ").Append(SerializerFieldName(derived.Type)).Append(".Serialize(typed),").AppendLine();
        }
        builder.AppendLine("            _ => throw new global::System.NotSupportedException(\"Runtime type is not registered in the closed DynamoDB polymorphic contract.\")");
        builder.AppendLine("        };");
        builder.Append("        attributes.Add(").Append(Literal(discriminatorName))
            .Append(", new global::Amazon.DynamoDBv2.Model.AttributeValue { S = value switch").AppendLine();
        builder.AppendLine("        {");
        foreach (var derived in derivedTypes)
        {
            builder.Append("            ").Append(derived.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))
                .Append(" => ").Append(Literal(derived.Discriminator)).AppendLine(",");
        }
        builder.AppendLine("            _ => throw new global::System.NotSupportedException(\"Runtime type is not registered in the closed DynamoDB polymorphic contract.\")");
        builder.AppendLine("        } });");
        builder.AppendLine("        return attributes;");
        builder.AppendLine("    }");
        builder.Append("    public ").Append(typeName)
            .AppendLine(" Deserialize(global::System.Collections.Generic.IReadOnlyDictionary<string, global::Amazon.DynamoDBv2.Model.AttributeValue> attributes)");
        builder.AppendLine("    {");
        builder.AppendLine("        global::System.ArgumentNullException.ThrowIfNull(attributes);");
        builder.Append("        if (!attributes.TryGetValue(").Append(Literal(discriminatorName))
            .AppendLine(", out var discriminator) || discriminator.S is null) throw new global::System.FormatException(\"DynamoDB polymorphic discriminator is missing or is not a string.\");");
        builder.AppendLine("        var payload = new global::System.Collections.Generic.Dictionary<string, global::Amazon.DynamoDBv2.Model.AttributeValue>(global::System.StringComparer.Ordinal);");
        builder.AppendLine("        foreach (var entry in attributes) payload.Add(entry.Key, entry.Value);");
        builder.Append("        payload.Remove(").Append(Literal(discriminatorName)).AppendLine(");");
        builder.AppendLine("        return discriminator.S switch");
        builder.AppendLine("        {");
        foreach (var derived in derivedTypes)
        {
            builder.Append("            ").Append(Literal(derived.Discriminator)).Append(" => ")
                .Append(SerializerFieldName(derived.Type)).Append(".Deserialize(payload),").AppendLine();
        }
        builder.AppendLine("            _ => throw new global::System.FormatException(\"DynamoDB polymorphic discriminator is unknown.\")");
        builder.AppendLine("        };");
        builder.AppendLine("    }");
        builder.AppendLine("}");
        context.AddSource(Safe(symbol.ToDisplayString()) + ".DynamoDbPolymorphicSerializer.g.cs",
            SourceText.From(builder.ToString(), Encoding.UTF8));
    }

    private static string Emit(INamedTypeSymbol symbol, IReadOnlyList<PropertyModel> properties,
        IMethodSymbol constructor, HashSet<PropertyModel> constructorProperties)
    {
        var typeName = symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var ns = symbol.ContainingNamespace.IsGlobalNamespace ? null : symbol.ContainingNamespace.ToDisplayString();
        var serializerName = symbol.Name + "DynamoDbDocumentSerializer";
        var builder = new StringBuilder();
        builder.AppendLine("// <auto-generated/>");
        builder.AppendLine("#nullable enable");
        if (ns is not null) builder.Append("namespace ").Append(ns).AppendLine(";");
        builder.Append("public sealed class ").Append(serializerName)
            .Append(" : global::Franz.Common.DynamoDB.Documents.IDynamoDbDocumentSerializer<")
            .Append(typeName).AppendLine(">");
        builder.AppendLine("{");
        builder.AppendLine("    private static global::System.Collections.Generic.List<T> ReadList<T>(global::Amazon.DynamoDBv2.Model.AttributeValue attribute, global::System.Func<global::Amazon.DynamoDBv2.Model.AttributeValue, T> deserialize)");
        builder.AppendLine("    {");
        builder.AppendLine("        if (attribute.L is null) throw new global::System.FormatException(\"Expected DynamoDB list attribute.\");");
        builder.AppendLine("        var values = new global::System.Collections.Generic.List<T>(attribute.L.Count);");
        builder.AppendLine("        foreach (var item in attribute.L) values.Add(deserialize(item));");
        builder.AppendLine("        return values;");
        builder.AppendLine("    }");
        builder.AppendLine("    private static global::Amazon.DynamoDBv2.Model.AttributeValue WriteStringSet<T>(global::System.Collections.Generic.IEnumerable<T> values, global::System.Func<T, string> serialize)");
        builder.AppendLine("    {");
        builder.AppendLine("        global::System.ArgumentNullException.ThrowIfNull(values);");
        builder.AppendLine("        var items = new global::System.Collections.Generic.List<string>();");
        builder.AppendLine("        var unique = new global::System.Collections.Generic.HashSet<string>(global::System.StringComparer.Ordinal);");
        builder.AppendLine("        foreach (var value in values) { if (value is null) throw new global::System.ArgumentException(\"DynamoDB sets cannot contain null values.\", nameof(values)); var item = serialize(value); if (!unique.Add(item)) throw new global::System.ArgumentException(\"DynamoDB sets cannot contain duplicate values.\", nameof(values)); items.Add(item); }");
        builder.AppendLine("        if (items.Count == 0) throw new global::System.ArgumentException(\"DynamoDB sets cannot be empty.\", nameof(values));");
        builder.AppendLine("        return new global::Amazon.DynamoDBv2.Model.AttributeValue { SS = items };");
        builder.AppendLine("    }");
        builder.AppendLine("    private static global::Amazon.DynamoDBv2.Model.AttributeValue WriteNumberSet<T>(global::System.Collections.Generic.IEnumerable<T> values, global::System.Func<T, string> serialize)");
        builder.AppendLine("    {");
        builder.AppendLine("        global::System.ArgumentNullException.ThrowIfNull(values);");
        builder.AppendLine("        var items = new global::System.Collections.Generic.List<string>();");
        builder.AppendLine("        var unique = new global::System.Collections.Generic.HashSet<T>();");
        builder.AppendLine("        foreach (var value in values) { if (!unique.Add(value)) throw new global::System.ArgumentException(\"DynamoDB sets cannot contain duplicate values.\", nameof(values)); items.Add(serialize(value)); }");
        builder.AppendLine("        if (items.Count == 0) throw new global::System.ArgumentException(\"DynamoDB sets cannot be empty.\", nameof(values));");
        builder.AppendLine("        return new global::Amazon.DynamoDBv2.Model.AttributeValue { NS = items };");
        builder.AppendLine("    }");
        builder.AppendLine("    private static global::Amazon.DynamoDBv2.Model.AttributeValue WriteBinarySet(global::System.Collections.Generic.IEnumerable<byte[]> values)");
        builder.AppendLine("    {");
        builder.AppendLine("        global::System.ArgumentNullException.ThrowIfNull(values);");
        builder.AppendLine("        var items = new global::System.Collections.Generic.List<global::System.IO.MemoryStream>();");
        builder.AppendLine("        var unique = new global::System.Collections.Generic.HashSet<string>(global::System.StringComparer.Ordinal);");
        builder.AppendLine("        foreach (var value in values) { if (value is null) throw new global::System.ArgumentException(\"DynamoDB sets cannot contain null values.\", nameof(values)); var key = global::System.Convert.ToBase64String(value); if (!unique.Add(key)) throw new global::System.ArgumentException(\"DynamoDB sets cannot contain duplicate values.\", nameof(values)); items.Add(new global::System.IO.MemoryStream((byte[])value.Clone(), false)); }");
        builder.AppendLine("        if (items.Count == 0) throw new global::System.ArgumentException(\"DynamoDB sets cannot be empty.\", nameof(values));");
        builder.AppendLine("        return new global::Amazon.DynamoDBv2.Model.AttributeValue { BS = items };");
        builder.AppendLine("    }");
        builder.AppendLine("    private static global::System.Collections.Generic.HashSet<T> ReadStringSet<T>(global::Amazon.DynamoDBv2.Model.AttributeValue attribute, global::System.Func<string, T> deserialize)");
        builder.AppendLine("    {");
        builder.AppendLine("        if (attribute.SS is null || attribute.SS.Count == 0) throw new global::System.FormatException(\"Expected non-empty DynamoDB string set.\");");
        builder.AppendLine("        var values = new global::System.Collections.Generic.HashSet<T>();");
        builder.AppendLine("        foreach (var item in attribute.SS) { if (item is null) throw new global::System.FormatException(\"DynamoDB string set cannot contain null values.\"); if (!values.Add(deserialize(item))) throw new global::System.FormatException(\"DynamoDB set contains duplicate values.\"); }");
        builder.AppendLine("        return values;");
        builder.AppendLine("    }");
        builder.AppendLine("    private static global::System.Collections.Generic.HashSet<T> ReadNumberSet<T>(global::Amazon.DynamoDBv2.Model.AttributeValue attribute, global::System.Func<string, T> deserialize)");
        builder.AppendLine("    {");
        builder.AppendLine("        if (attribute.NS is null || attribute.NS.Count == 0) throw new global::System.FormatException(\"Expected non-empty DynamoDB number set.\");");
        builder.AppendLine("        var values = new global::System.Collections.Generic.HashSet<T>();");
        builder.AppendLine("        foreach (var item in attribute.NS) { if (item is null) throw new global::System.FormatException(\"DynamoDB number set cannot contain null values.\"); if (!values.Add(deserialize(item))) throw new global::System.FormatException(\"DynamoDB set contains duplicate values.\"); }");
        builder.AppendLine("        return values;");
        builder.AppendLine("    }");
        builder.AppendLine("    private sealed class ByteArrayComparer : global::System.Collections.Generic.IEqualityComparer<byte[]>");
        builder.AppendLine("    {");
        builder.AppendLine("        public static ByteArrayComparer Instance { get; } = new();");
        builder.AppendLine("        public bool Equals(byte[]? left, byte[]? right) => left is null ? right is null : right is not null && global::System.Linq.Enumerable.SequenceEqual(left, right);");
        builder.AppendLine("        public int GetHashCode(byte[] value) { var hash = new global::System.HashCode(); foreach (var item in value) hash.Add(item); return hash.ToHashCode(); }");
        builder.AppendLine("    }");
        builder.AppendLine("    private static global::System.Collections.Generic.HashSet<byte[]> ReadBinarySet(global::Amazon.DynamoDBv2.Model.AttributeValue attribute)");
        builder.AppendLine("    {");
        builder.AppendLine("        if (attribute.BS is null || attribute.BS.Count == 0) throw new global::System.FormatException(\"Expected non-empty DynamoDB binary set.\");");
        builder.AppendLine("        var values = new global::System.Collections.Generic.HashSet<byte[]>(ByteArrayComparer.Instance);");
        builder.AppendLine("        foreach (var item in attribute.BS) { if (item is null) throw new global::System.FormatException(\"DynamoDB binary set cannot contain null values.\"); var bytes = item.ToArray(); if (!values.Add(bytes)) throw new global::System.FormatException(\"DynamoDB set contains duplicate values.\"); }");
        builder.AppendLine("        return values;");
        builder.AppendLine("    }");
        builder.AppendLine("    private static global::System.Collections.Generic.Dictionary<string, T> ReadDictionary<T>(global::Amazon.DynamoDBv2.Model.AttributeValue attribute, global::System.Func<global::Amazon.DynamoDBv2.Model.AttributeValue, T> deserialize)");
        builder.AppendLine("    {");
        builder.AppendLine("        if (attribute.M is null) throw new global::System.FormatException(\"Expected DynamoDB map attribute.\");");
        builder.AppendLine("        var values = new global::System.Collections.Generic.Dictionary<string, T>(attribute.M.Count, global::System.StringComparer.Ordinal);");
        builder.AppendLine("        foreach (var entry in attribute.M) values.Add(entry.Key, deserialize(entry.Value));");
        builder.AppendLine("        return values;");
        builder.AppendLine("    }");
        foreach (var nestedType in GetSerializerTypes(properties.Select(property => property.Symbol.Type)))
        {
            builder.Append("    private static readonly ").Append(SerializerTypeName(nestedType)).Append(' ')
                .Append(SerializerFieldName(nestedType)).Append(" = new();").AppendLine();
        }
        foreach (var property in properties.Where(property => property.Converter is not null))
        {
            builder.Append("    private readonly ").Append(property.Converter!.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))
                .Append(" _converter_").Append(Safe(property.Symbol.Name)).Append(" = new ")
                .Append(property.Converter.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)).AppendLine("();");
        }

        builder.Append("    public global::System.Collections.Generic.Dictionary<string, global::Amazon.DynamoDBv2.Model.AttributeValue> Serialize(")
            .Append(typeName).AppendLine(" value)");
        builder.AppendLine("    {");
        builder.AppendLine("        global::System.ArgumentNullException.ThrowIfNull(value);");
        builder.AppendLine("        var attributes = new global::System.Collections.Generic.Dictionary<string, global::Amazon.DynamoDBv2.Model.AttributeValue>(global::System.StringComparer.Ordinal);");
        foreach (var property in properties)
        {
            var member = "value." + Escape(property.Symbol.Name);
            var nullableValue = property.Symbol.Type is INamedTypeSymbol nullableType
                && nullableType.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
            var nullableReference = property.Symbol.Type.IsReferenceType
                && property.Symbol.NullableAnnotation == NullableAnnotation.Annotated;
            var nullable = nullableValue || nullableReference;
            var serializedExpression = nullableValue ? member + ".Value" : member;
            builder.Append("        attributes[").Append(Literal(property.Name)).Append("] = ");
            if (property.IsSet)
            {
                builder.Append(nullable
                    ? member + " is null ? new global::Amazon.DynamoDBv2.Model.AttributeValue { NULL = true } : "
                    : string.Empty);
                builder.Append(ToSetAttribute(property, nullableValue ? member + ".Value" : member)).AppendLine(";");
            }
            else if (property.Converter is not null)
            {
                if (nullable)
                {
                    builder.Append(member).Append(" is null ? new global::Amazon.DynamoDBv2.Model.AttributeValue { NULL = true } : ")
                        .Append("((global::Franz.Common.DynamoDB.Documents.IDynamoDbValueConverter<")
                        .Append(property.Symbol.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))
                        .Append(">)_converter_").Append(Safe(property.Symbol.Name)).Append(").ToAttributeValue(").Append(member).AppendLine(");");
                }
                else
                {
                    builder.Append("((global::Franz.Common.DynamoDB.Documents.IDynamoDbValueConverter<")
                        .Append(property.Symbol.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))
                        .Append(">)_converter_").Append(Safe(property.Symbol.Name)).Append(").ToAttributeValue(").Append(member).AppendLine(");");
                }
            }
            else if (nullable)
            {
                builder.Append(member).Append(" is null ? new global::Amazon.DynamoDBv2.Model.AttributeValue { NULL = true } : ")
                    .Append(ToAttributeForProperty(property, serializedExpression)).AppendLine(";");
            }
            else
            {
                builder.Append(ToAttributeForProperty(property, member)).AppendLine(";");
            }
        }
        builder.AppendLine("        return attributes;");
        builder.AppendLine("    }");
        builder.Append("    public ").Append(typeName)
            .AppendLine(" Deserialize(global::System.Collections.Generic.IReadOnlyDictionary<string, global::Amazon.DynamoDBv2.Model.AttributeValue> attributes)");
        builder.AppendLine("    {");
        builder.AppendLine("        global::System.ArgumentNullException.ThrowIfNull(attributes);");
        foreach (var property in properties)
        {
            var local = "value_" + Safe(property.Symbol.Name);
            builder.Append("        ").Append(property.Symbol.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))
                .Append(' ').Append(local).AppendLine(" = default!;");
            builder.Append("        if (!attributes.TryGetValue(").Append(Literal(property.Name)).Append(", out var attribute_")
                .Append(Safe(property.Symbol.Name)).AppendLine("))");
            builder.AppendLine("        {");
            if (property.Required)
                builder.Append("            throw new global::System.FormatException(").Append(Literal("Required DynamoDB attribute '" + property.Name + "' is missing.")).AppendLine(");");
            builder.AppendLine("        }");
            builder.AppendLine("        else");
            builder.AppendLine("        {");
            if (property.Required)
                builder.Append("            if (attribute_").Append(Safe(property.Symbol.Name)).Append(".NULL == true) throw new global::System.FormatException(")
                    .Append(Literal("Required DynamoDB attribute '" + property.Name + "' cannot be NULL.")).AppendLine(");");
            builder.Append("            ").Append(local).Append(" = ");
            if (property.IsSet)
            {
                builder.Append(FromSetAttribute(property, "attribute_" + Safe(property.Symbol.Name))).AppendLine(";");
            }
            else if (property.Converter is not null)
            {
                if (property.Symbol.NullableAnnotation == NullableAnnotation.Annotated
                    || property.Symbol.Type is INamedTypeSymbol converterNullable && converterNullable.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
                {
                    builder.Append("attribute_").Append(Safe(property.Symbol.Name)).Append(".NULL == true ? default : ");
                }
                builder.Append("((global::Franz.Common.DynamoDB.Documents.IDynamoDbValueConverter<")
                    .Append(property.Symbol.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))
                    .Append(">)_converter_").Append(Safe(property.Symbol.Name)).Append(").FromAttributeValue(attribute_")
                    .Append(Safe(property.Symbol.Name)).AppendLine(");");
            }
            else
            {
                builder.Append(FromAttributeForProperty(property, "attribute_" + Safe(property.Symbol.Name))).AppendLine(";");
            }
            builder.AppendLine("        }");
        }

        var arguments = constructor.Parameters.Select(parameter =>
            "value_" + Safe(properties.First(property => string.Equals(property.Symbol.Name, parameter.Name, StringComparison.OrdinalIgnoreCase)).Symbol.Name));
        var remainingProperties = properties.Where(property => !constructorProperties.Contains(property)).ToArray();
        builder.Append("        var result = new ").Append(typeName).Append('(').Append(string.Join(", ", arguments)).Append(')');
        if (remainingProperties.Length > 0)
        {
            builder.AppendLine();
            builder.AppendLine("        {");
            foreach (var property in remainingProperties)
                builder.Append("            ").Append(Escape(property.Symbol.Name)).Append(" = value_").Append(Safe(property.Symbol.Name)).AppendLine(",");
            builder.AppendLine("        };");
        }
        else
        {
            builder.AppendLine(";");
        }
        builder.AppendLine("        return result;");
        builder.AppendLine("    }");
        builder.AppendLine("}");
        return builder.ToString();
    }

    private static string ToAttribute(ITypeSymbol type, string expression)
    {
        var actual = NullableUnderlying(type);
        if (actual.SpecialType == SpecialType.System_Single)
            return "new global::Amazon.DynamoDBv2.Model.AttributeValue { N = global::System.Single.IsFinite(" + expression + ") ? " + expression + ".ToString(global::System.Globalization.CultureInfo.InvariantCulture) : throw new global::System.ArgumentOutOfRangeException(\"value\", \"DynamoDB numbers must be finite.\") }";
        if (actual.SpecialType == SpecialType.System_Double)
            return "new global::Amazon.DynamoDBv2.Model.AttributeValue { N = global::System.Double.IsFinite(" + expression + ") ? " + expression + ".ToString(global::System.Globalization.CultureInfo.InvariantCulture) : throw new global::System.ArgumentOutOfRangeException(\"value\", \"DynamoDB numbers must be finite.\") }";

        var code = actual.SpecialType switch
        {
            SpecialType.System_String => "new global::Amazon.DynamoDBv2.Model.AttributeValue { S = " + expression + " }",
            SpecialType.System_Boolean => "new global::Amazon.DynamoDBv2.Model.AttributeValue { BOOL = " + expression + " }",
            SpecialType.System_Byte or SpecialType.System_SByte or SpecialType.System_Int16 or SpecialType.System_UInt16
                or SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64
                or SpecialType.System_Decimal
                => "new global::Amazon.DynamoDBv2.Model.AttributeValue { N = " + expression + ".ToString(global::System.Globalization.CultureInfo.InvariantCulture) }",
            _ => null
        };
        if (code is not null) return code;
        var name = actual.ToDisplayString();
        if (IsByteArray(actual)) return "new global::Amazon.DynamoDBv2.Model.AttributeValue { B = new global::System.IO.MemoryStream((byte[])" + expression + ".Clone(), false) }";
        if (name == "System.Guid") return "new global::Amazon.DynamoDBv2.Model.AttributeValue { S = " + expression + ".ToString(\"D\") }";
        if (name == "System.DateTime") return "new global::Amazon.DynamoDBv2.Model.AttributeValue { S = (" + expression + ".Kind == global::System.DateTimeKind.Utc ? " + expression + " : throw new global::System.ArgumentException(\"DynamoDB DateTime values must have DateTimeKind.Utc.\")).ToString(\"O\", global::System.Globalization.CultureInfo.InvariantCulture) }";
        if (name == "System.DateTimeOffset") return "new global::Amazon.DynamoDBv2.Model.AttributeValue { S = " + expression + ".ToUniversalTime().ToString(\"O\", global::System.Globalization.CultureInfo.InvariantCulture) }";
        if (actual.TypeKind == TypeKind.Enum) return "new global::Amazon.DynamoDBv2.Model.AttributeValue { S = " + expression + ".ToString() }";
        if (actual is INamedTypeSymbol polymorphicType && HasAttribute(polymorphicType, PolymorphicDocumentAttribute))
            return "new global::Amazon.DynamoDBv2.Model.AttributeValue { M = " + SerializerFieldName(polymorphicType) + ".Serialize(" + expression + ") }";
        if (actual is INamedTypeSymbol documentType && HasAttribute(documentType, DocumentAttribute))
            return "new global::Amazon.DynamoDBv2.Model.AttributeValue { M = " + SerializerFieldName(documentType) + ".Serialize(" + expression + ") }";
        return "throw new global::System.NotSupportedException()";
    }

    private static string FromAttribute(ITypeSymbol type, string attribute, bool required)
    {
        var actual = NullableUnderlying(type);
        var nullable = !SymbolEqualityComparer.Default.Equals(actual, type)
            || (type.IsReferenceType && type.NullableAnnotation == NullableAnnotation.Annotated);
        var field = actual.SpecialType == SpecialType.System_String ? "S"
            : actual.SpecialType == SpecialType.System_Boolean ? "BOOL"
            : IsNumeric(actual) ? "N"
            : IsByteArray(actual) ? "B"
            : actual is INamedTypeSymbol documentType && HasAttribute(documentType, DocumentAttribute) ? "M"
            : actual is INamedTypeSymbol polymorphicType && HasAttribute(polymorphicType, PolymorphicDocumentAttribute) ? "M"
            : "S";
        var conversion = actual.SpecialType switch
        {
            SpecialType.System_String => attribute + ".S",
            SpecialType.System_Boolean => attribute + ".BOOL ?? throw new global::System.FormatException(\"Expected DynamoDB BOOL attribute.\")",
            SpecialType.System_Byte => "byte.Parse(" + attribute + ".N!, global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_SByte => "sbyte.Parse(" + attribute + ".N!, global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_Int16 => "short.Parse(" + attribute + ".N!, global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_UInt16 => "ushort.Parse(" + attribute + ".N!, global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_Int32 => "int.Parse(" + attribute + ".N!, global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_UInt32 => "uint.Parse(" + attribute + ".N!, global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_Int64 => "long.Parse(" + attribute + ".N!, global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_UInt64 => "ulong.Parse(" + attribute + ".N!, global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_Decimal => "decimal.Parse(" + attribute + ".N!, global::System.Globalization.NumberStyles.Float, global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_Single => "global::System.Single.Parse(" + attribute + ".N!, global::System.Globalization.NumberStyles.Float, global::System.Globalization.CultureInfo.InvariantCulture) is var parsedSingle && global::System.Single.IsFinite(parsedSingle) ? parsedSingle : throw new global::System.FormatException(\"DynamoDB numeric value is outside the finite Single range.\")",
            SpecialType.System_Double => "global::System.Double.Parse(" + attribute + ".N!, global::System.Globalization.NumberStyles.Float, global::System.Globalization.CultureInfo.InvariantCulture) is var parsedDouble && global::System.Double.IsFinite(parsedDouble) ? parsedDouble : throw new global::System.FormatException(\"DynamoDB numeric value is outside the finite Double range.\")",
            _ => null
        };
        if (actual.ToDisplayString() == "System.Guid") conversion = "global::System.Guid.ParseExact(" + attribute + ".S!, \"D\")";
        if (actual.ToDisplayString() == "System.DateTime") conversion = "global::System.DateTime.Parse(" + attribute + ".S!, global::System.Globalization.CultureInfo.InvariantCulture, global::System.Globalization.DateTimeStyles.RoundtripKind)";
        if (actual.ToDisplayString() == "System.DateTimeOffset") conversion = "global::System.DateTimeOffset.Parse(" + attribute + ".S!, global::System.Globalization.CultureInfo.InvariantCulture, global::System.Globalization.DateTimeStyles.RoundtripKind)";
        if (actual.TypeKind == TypeKind.Enum) conversion = "global::System.Enum.Parse<" + actual.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + ">(" + attribute + ".S!, false)";
        if (IsByteArray(actual)) conversion = attribute + ".B is null ? throw new global::System.FormatException(\"Expected DynamoDB Binary attribute.\") : " + attribute + ".B.ToArray()";
        if (actual is INamedTypeSymbol polymorphicDocumentType && HasAttribute(polymorphicDocumentType, PolymorphicDocumentAttribute))
            conversion = attribute + ".M is null ? throw new global::System.FormatException(\"Expected DynamoDB polymorphic document map attribute.\") : " + SerializerFieldName(polymorphicDocumentType) + ".Deserialize(" + attribute + ".M)";
        if (actual is INamedTypeSymbol nestedDocumentType && HasAttribute(nestedDocumentType, DocumentAttribute))
            conversion = attribute + ".M is null ? throw new global::System.FormatException(\"Expected DynamoDB nested document map attribute.\") : " + SerializerFieldName(nestedDocumentType) + ".Deserialize(" + attribute + ".M)";
        if (conversion is null) return "throw new global::System.NotSupportedException()";
        var guard = field == "BOOL" ? attribute + ".BOOL.HasValue" : field == "B" ? attribute + ".B is not null" : attribute + "." + field + " is not null";
        var result = "(" + guard + " ? " + conversion + " : throw new global::System.FormatException(\"DynamoDB attribute has an unexpected or missing type.\") )";
        return nullable
            ? "(" + attribute + ".NULL == true ? default("
                + type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + ") : " + result + ")"
            : result;
    }

    private static string ToSetAttribute(PropertyModel property, string expression)
    {
        if (!TryGetSetShape(property.Symbol.Type, out var elementType))
            return "throw new global::System.NotSupportedException()";

        var actual = NullableUnderlying(elementType);
        if (IsByteArray(actual))
            return "WriteBinarySet(" + expression + ")";
        var isEnum = actual.TypeKind == TypeKind.Enum;
        var isString = actual.SpecialType == SpecialType.System_String;
        if (isString || isEnum)
        {
            var conversion = isEnum
                ? "item => item.ToString()"
                : "item => item";
            return "WriteStringSet(" + expression + ", " + conversion + ")";
        }

        var formatter = actual.SpecialType == SpecialType.System_Single
            ? "item => global::System.Single.IsFinite(item) ? item.ToString(global::System.Globalization.CultureInfo.InvariantCulture) : throw new global::System.ArgumentOutOfRangeException(\"value\", \"DynamoDB numbers must be finite.\")"
            : actual.SpecialType == SpecialType.System_Double
                ? "item => global::System.Double.IsFinite(item) ? item.ToString(global::System.Globalization.CultureInfo.InvariantCulture) : throw new global::System.ArgumentOutOfRangeException(\"value\", \"DynamoDB numbers must be finite.\")"
                : "item => item.ToString(global::System.Globalization.CultureInfo.InvariantCulture)";
        return "WriteNumberSet(" + expression + ", " + formatter + ")";
    }

    private static string FromSetAttribute(PropertyModel property, string attribute)
    {
        if (!TryGetSetShape(property.Symbol.Type, out var elementType))
            return "throw new global::System.NotSupportedException()";
        var actual = NullableUnderlying(elementType);
        var isBinary = IsByteArray(actual);
        var isNumber = IsNumeric(actual);
        var field = isBinary ? "BS" : isNumber ? "NS" : "SS";
        string expression;
        if (isBinary)
        {
            expression = "ReadBinarySet(" + attribute + ")";
        }
        else
        {
            var parser = actual.TypeKind == TypeKind.Enum
                ? "item => global::System.Enum.Parse<" + actual.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + ">(item, false)"
                : "item => " + ParseSetNumber(actual, "item");
            expression = (isNumber ? "ReadNumberSet" : "ReadStringSet") + "<"
                + elementType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + ">("
                + attribute + ", " + parser + ")";
        }

        var nullable = property.Symbol.Type.IsReferenceType
            && property.Symbol.Type.NullableAnnotation == NullableAnnotation.Annotated;
        var guard = attribute + "." + field + " is not null";
        var read = "(" + guard + " ? " + expression + " : throw new global::System.FormatException(\"DynamoDB attribute has an unexpected or missing set type.\"))";
        return nullable
            ? "(" + attribute + ".NULL == true ? default(" + property.Symbol.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + ") : " + read + ")"
            : read;
    }

    private static string ParseSetNumber(ITypeSymbol type, string expression)
        => type.SpecialType switch
        {
            SpecialType.System_Byte => "byte.Parse(" + expression + ", global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_SByte => "sbyte.Parse(" + expression + ", global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_Int16 => "short.Parse(" + expression + ", global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_UInt16 => "ushort.Parse(" + expression + ", global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_Int32 => "int.Parse(" + expression + ", global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_UInt32 => "uint.Parse(" + expression + ", global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_Int64 => "long.Parse(" + expression + ", global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_UInt64 => "ulong.Parse(" + expression + ", global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_Decimal => "decimal.Parse(" + expression + ", global::System.Globalization.NumberStyles.Float, global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_Single => "global::System.Single.Parse(" + expression + ", global::System.Globalization.NumberStyles.Float, global::System.Globalization.CultureInfo.InvariantCulture) is var parsedSingle && global::System.Single.IsFinite(parsedSingle) ? parsedSingle : throw new global::System.FormatException(\"DynamoDB numeric set value is outside the finite Single range.\")",
            SpecialType.System_Double => "global::System.Double.Parse(" + expression + ", global::System.Globalization.NumberStyles.Float, global::System.Globalization.CultureInfo.InvariantCulture) is var parsedDouble && global::System.Double.IsFinite(parsedDouble) ? parsedDouble : throw new global::System.FormatException(\"DynamoDB numeric set value is outside the finite Double range.\")",
            _ => "throw new global::System.NotSupportedException()"
        };

    private static bool TryGetSetShape(ITypeSymbol type, out ITypeSymbol elementType)
    {
        if (type is INamedTypeSymbol named && named.TypeArguments.Length == 1
            && named.OriginalDefinition.ToDisplayString() is
                "System.Collections.Generic.HashSet<T>"
                or "System.Collections.Generic.ISet<T>"
                or "System.Collections.Generic.IReadOnlySet<T>")
        {
            elementType = named.TypeArguments[0];
            return true;
        }

        elementType = type;
        return false;
    }

    private static bool IsSupportedSetElement(ITypeSymbol type)
    {
        if (type.NullableAnnotation == NullableAnnotation.Annotated
            || type is INamedTypeSymbol nullable && nullable.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
            return false;
        var actual = NullableUnderlying(type);
        return actual.SpecialType == SpecialType.System_String
            || actual.TypeKind == TypeKind.Enum
            || IsNumeric(actual)
            || IsByteArray(actual);
    }

    private static string ToAttributeForProperty(PropertyModel property, string expression)
    {
        if (property.IsSet)
            return ToSetAttribute(property, expression);
        if (!TryGetCollectionShape(property.Symbol.Type, out var kind, out var elementType))
            return ToAttribute(property.Symbol.Type, expression);

        if (kind == CollectionKind.Dictionary)
        {
            var pair = "entry_" + Safe(property.Symbol.Name);
            var valueExpression = ToElementAttribute(elementType, pair + ".Value");
            return "new global::Amazon.DynamoDBv2.Model.AttributeValue { M = global::System.Linq.Enumerable.ToDictionary("
                + expression + ", " + pair + " => " + pair + ".Key, " + pair + " => " + valueExpression
                + ", global::System.StringComparer.Ordinal) }";
        }

        var item = "item_" + Safe(property.Symbol.Name);
        var itemAttribute = ToElementAttribute(elementType, item);
        return "new global::Amazon.DynamoDBv2.Model.AttributeValue { L = global::System.Linq.Enumerable.ToList("
            + "global::System.Linq.Enumerable.Select(" + expression + ", " + item
            + " => " + itemAttribute + ")) }";
    }

    private static string ToElementAttribute(ITypeSymbol type, string expression)
    {
        var nullableValue = type is INamedTypeSymbol named
            && named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
        var nullableReference = type.IsReferenceType && type.NullableAnnotation == NullableAnnotation.Annotated;
        if (nullableValue)
            return expression + ".HasValue ? " + ToAttribute(type, expression + ".Value")
                + " : new global::Amazon.DynamoDBv2.Model.AttributeValue { NULL = true }";
        if (nullableReference)
            return expression + " is null ? new global::Amazon.DynamoDBv2.Model.AttributeValue { NULL = true } : "
                + ToAttribute(type, expression);
        return ToAttribute(type, expression);
    }

    private static string FromAttributeForProperty(PropertyModel property, string attribute)
    {
        if (property.IsSet)
            return FromSetAttribute(property, attribute);
        if (!TryGetCollectionShape(property.Symbol.Type, out var kind, out var elementType))
            return FromAttribute(property.Symbol.Type, attribute, property.Required);

        string expression;
        if (kind == CollectionKind.Dictionary)
        {
            var item = "entry_" + Safe(property.Symbol.Name);
            expression = "ReadDictionary<" + elementType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
                + ">(" + attribute + ", " + item + " => "
                + FromAttribute(elementType, item, false) + ")";
        }
        else
        {
            var item = "item_" + Safe(property.Symbol.Name);
            var listExpression = "ReadList<" + elementType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
                + ">(" + attribute + ", " + item + " => " + FromAttribute(elementType, item, false) + ")";
            expression = kind == CollectionKind.Array
                ? "global::System.Linq.Enumerable.ToArray(" + listExpression + ")"
                : listExpression;
        }

        var nullableContainer = property.Symbol.Type.IsReferenceType
            && property.Symbol.Type.NullableAnnotation == NullableAnnotation.Annotated;
        return nullableContainer
            ? "(" + attribute + ".NULL == true ? default("
                + property.Symbol.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + ") : " + expression + ")"
            : expression;
    }

    private static bool TryGetCollectionShape(ITypeSymbol type, out CollectionKind kind, out ITypeSymbol elementType)
    {
        if (type is IArrayTypeSymbol array && array.Rank == 1 && !IsByteArray(array))
        {
            kind = CollectionKind.Array;
            elementType = array.ElementType;
            return IsSupportedValue(elementType);
        }

        if (type is not INamedTypeSymbol named || named.TypeArguments.Length is not (1 or 2))
        {
            kind = CollectionKind.None;
            elementType = type;
            return false;
        }

        var definition = named.OriginalDefinition.ToDisplayString();
        if (named.TypeArguments.Length == 2 && named.TypeArguments[0].SpecialType == SpecialType.System_String
            && definition is "System.Collections.Generic.Dictionary<TKey, TValue>"
                or "System.Collections.Generic.IDictionary<TKey, TValue>"
                or "System.Collections.Generic.IReadOnlyDictionary<TKey, TValue>")
        {
            kind = CollectionKind.Dictionary;
            elementType = named.TypeArguments[1];
            return IsSupportedValue(elementType);
        }

        if (named.TypeArguments.Length == 1 && definition is
            "System.Collections.Generic.List<T>"
            or "System.Collections.Generic.IList<T>"
            or "System.Collections.Generic.ICollection<T>"
            or "System.Collections.Generic.IReadOnlyList<T>"
            or "System.Collections.Generic.IReadOnlyCollection<T>"
            or "System.Collections.Generic.IEnumerable<T>")
        {
            kind = CollectionKind.List;
            elementType = named.TypeArguments[0];
            return IsSupportedValue(elementType);
        }

        kind = CollectionKind.None;
        elementType = type;
        return false;
    }

    private static bool IsSupportedScalar(ITypeSymbol type)
    {
        var actual = NullableUnderlying(type);
        return actual.SpecialType is SpecialType.System_String or SpecialType.System_Boolean or SpecialType.System_Byte
            or SpecialType.System_SByte or SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Int32
            or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64 or SpecialType.System_Decimal
            or SpecialType.System_Single or SpecialType.System_Double
            || actual.TypeKind == TypeKind.Enum
            || IsByteArray(actual)
            || actual.ToDisplayString() is "System.Guid" or "System.DateTime" or "System.DateTimeOffset";
    }

    private static bool IsSupportedValue(ITypeSymbol type)
    {
        var actual = NullableUnderlying(type);
        return IsSupportedScalar(actual)
            || actual is INamedTypeSymbol documentType && HasAttribute(documentType, DocumentAttribute)
            || actual is INamedTypeSymbol polymorphicType && HasAttribute(polymorphicType, PolymorphicDocumentAttribute);
    }

    private static bool IsSupported(ITypeSymbol type)
        => IsSupportedValue(type) || TryGetCollectionShape(type, out _, out _);

    private static IEnumerable<INamedTypeSymbol> GetSerializerTypes(IEnumerable<ITypeSymbol> propertyTypes)
    {
        var seen = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        foreach (var propertyType in propertyTypes)
        {
            foreach (var serializerType in GetSerializerTypes(propertyType))
            {
                if (seen.Add(serializerType))
                    yield return serializerType;
            }
        }
    }

    private static IEnumerable<INamedTypeSymbol> GetSerializerTypes(ITypeSymbol type)
    {
        var actual = NullableUnderlying(type);
        if (actual is IArrayTypeSymbol array)
        {
            foreach (var nested in GetSerializerTypes(array.ElementType))
                yield return nested;
            yield break;
        }

        if (actual is not INamedTypeSymbol named)
            yield break;

        if (HasAttribute(named, DocumentAttribute) || HasAttribute(named, PolymorphicDocumentAttribute))
        {
            yield return named;
            yield break;
        }

        foreach (var argument in named.TypeArguments)
        {
            foreach (var nested in GetSerializerTypes(argument))
                yield return nested;
        }
    }

    private static string SerializerFieldName(INamedTypeSymbol serializerType)
    {
        var nonNullableType = serializerType.WithNullableAnnotation(NullableAnnotation.NotAnnotated);
        var identity = nonNullableType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var builder = new StringBuilder(identity.Length * 2);
        foreach (var value in Encoding.UTF8.GetBytes(identity))
            builder.Append(value.ToString("X2", CultureInfo.InvariantCulture));
        return "_nestedSerializer_" + builder;
    }

    private static string SerializerTypeName(INamedTypeSymbol documentType)
    {
        var nonNullableType = documentType.WithNullableAnnotation(NullableAnnotation.NotAnnotated);
        var ns = nonNullableType.ContainingNamespace.IsGlobalNamespace ? string.Empty : nonNullableType.ContainingNamespace.ToDisplayString() + ".";
        return "global::" + ns + nonNullableType.Name + "DynamoDbDocumentSerializer";
    }

    private static bool ContainsRecursiveDocumentGraph(INamedTypeSymbol root)
    {
        var active = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        var completed = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        return Visit(root, active, completed);
    }

    private static bool Visit(INamedTypeSymbol current, HashSet<INamedTypeSymbol> active, HashSet<INamedTypeSymbol> completed)
    {
        if (active.Contains(current)) return true;
        if (completed.Contains(current)) return false;
        active.Add(current);
        foreach (var property in current.GetMembers().OfType<IPropertySymbol>())
        {
            if (HasAttribute(property, IgnoreAttribute)) continue;
            foreach (var nested in GetNestedDocumentTypes(property.Type))
                if (Visit(nested, active, completed)) return true;
        }
        active.Remove(current);
        completed.Add(current);
        return false;
    }

    private static IEnumerable<INamedTypeSymbol> GetNestedDocumentTypes(ITypeSymbol type)
    {
        var actual = NullableUnderlying(type);
        if (actual is IArrayTypeSymbol array)
        {
            foreach (var nested in GetNestedDocumentTypes(array.ElementType)) yield return nested;
            yield break;
        }
        if (actual is not INamedTypeSymbol named) yield break;
        if (HasAttribute(named, PolymorphicDocumentAttribute))
        {
            foreach (var derivedType in GetDerivedTypes(named))
                yield return derivedType;
            yield break;
        }
        if (HasAttribute(named, DocumentAttribute))
        {
            yield return named;
            yield break;
        }
        foreach (var argument in named.TypeArguments)
            foreach (var nested in GetNestedDocumentTypes(argument)) yield return nested;
    }

    private static IEnumerable<INamedTypeSymbol> GetDerivedTypes(INamedTypeSymbol polymorphicInterface)
    {
        foreach (var attribute in polymorphicInterface.GetAttributes()
            .Where(attribute => attribute.AttributeClass?.ToDisplayString() == DerivedTypeAttribute))
        {
            if (attribute.ConstructorArguments.FirstOrDefault().Value is INamedTypeSymbol derivedType)
                yield return derivedType;
        }
    }

    private static bool IsByteArray(ITypeSymbol type)
        => type is IArrayTypeSymbol array && array.Rank == 1 && array.ElementType.SpecialType == SpecialType.System_Byte;

    private static bool IsNumeric(ITypeSymbol type) => type.SpecialType is SpecialType.System_Byte or SpecialType.System_SByte
        or SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Int32 or SpecialType.System_UInt32
        or SpecialType.System_Int64 or SpecialType.System_UInt64 or SpecialType.System_Decimal or SpecialType.System_Single
        or SpecialType.System_Double;

    private static ITypeSymbol NullableUnderlying(ITypeSymbol type)
        => type is INamedTypeSymbol named && named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            ? named.TypeArguments[0] : type;

    private static bool IsValidConverter(INamedTypeSymbol converter, ITypeSymbol propertyType)
        => converter.DeclaredAccessibility == Accessibility.Public && !converter.IsAbstract && converter.TypeKind == TypeKind.Class
            && converter.InstanceConstructors.Any(ctor => ctor.Parameters.Length == 0 && ctor.DeclaredAccessibility == Accessibility.Public)
            && converter.AllInterfaces.Any(contract => contract.OriginalDefinition.ToDisplayString()
                == "Franz.Common.DynamoDB.Documents.IDynamoDbValueConverter<TValue>"
                && SymbolEqualityComparer.Default.Equals(contract.TypeArguments[0], propertyType));

    private static bool HasAttribute(ISymbol symbol, string metadataName)
        => symbol.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == metadataName);

    private static string? GetStringArgument(ISymbol symbol, string metadataName)
        => symbol.GetAttributes().FirstOrDefault(attribute => attribute.AttributeClass?.ToDisplayString() == metadataName)
            ?.ConstructorArguments.FirstOrDefault().Value as string;

    private static INamedTypeSymbol? GetTypeArgument(ISymbol symbol, string metadataName)
        => symbol.GetAttributes().FirstOrDefault(attribute => attribute.AttributeClass?.ToDisplayString() == metadataName)
            ?.ConstructorArguments.FirstOrDefault().Value as INamedTypeSymbol;

    private static string Safe(string value)
        => new string(value.Select(character => char.IsLetterOrDigit(character) ? character : '_').ToArray());

    private static string Escape(string value)
        => SyntaxFacts.GetKeywordKind(value) == SyntaxKind.None ? value : "@" + value;

    private static string Literal(string value)
        => SymbolDisplay.FormatLiteral(value, true);

    private enum CollectionKind
    {
        None,
        Array,
        List,
        Dictionary
    }

    private sealed class PropertyModel
    {
        public PropertyModel(IPropertySymbol symbol, string name, bool required, INamedTypeSymbol? converter, bool isSet)
        {
            Symbol = symbol;
            Name = name;
            Required = required;
            Converter = converter;
            IsSet = isSet;
        }
        public IPropertySymbol Symbol { get; }
        public string Name { get; }
        public bool Required { get; }
        public INamedTypeSymbol? Converter { get; }
        public bool IsSet { get; }
    }
}
