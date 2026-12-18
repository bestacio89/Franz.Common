using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Franz.Common.DynamoDB.Documents;
using Franz.Common.DynamoDB.Exceptions;
using Franz.Common.DynamoDB.Keys;
using Franz.Common.DynamoDB.Tenancy;

namespace Franz.Common.DynamoDB.Repositories;

/// <summary>Provides tenant-scoped point persistence with conditional optimistic concurrency.</summary>
public sealed class DynamoDbDocumentRepository<T>
{
    private readonly IAmazonDynamoDB _client;
    private readonly DynamoDbTenantKeyResolver _keyResolver;
    private readonly DynamoDbTableDefinition _table;
    private readonly IDynamoDbDocumentSerializer<T> _serializer;

    public DynamoDbDocumentRepository(
        IAmazonDynamoDB client,
        DynamoDbTenantKeyResolver keyResolver,
        DynamoDbTableDefinition table,
        IDynamoDbDocumentSerializer<T> serializer)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(keyResolver);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(serializer);

        _client = client;
        _keyResolver = keyResolver;
        _table = table;
        _serializer = serializer;
    }

    /// <summary>Creates a document only when the complete primary key is not already present.</summary>
    public async Task<DynamoDbDocument<T>> CreateAsync(
        string logicalPartitionKey,
        DynamoDbKeyValue? sortKey,
        T value,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(value);
        var key = ResolveKey(logicalPartitionKey, sortKey);
        var item = CreateItem(value, key, version: 1);
        var request = new PutItemRequest
        {
            TableName = _table.TableName,
            Item = item,
            ConditionExpression = "attribute_not_exists(#partitionKey)",
            ExpressionAttributeNames = new Dictionary<string, string>
            {
                ["#partitionKey"] = _table.PartitionKeyAttributeName
            }
        };

        try
        {
            await _client.PutItemAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (ConditionalCheckFailedException exception)
        {
            throw new DynamoDbDocumentAlreadyExistsException(
                $"A DynamoDB document already exists in table '{_table.TableName}' for the resolved key.",
                exception);
        }

        return new DynamoDbDocument<T>(value, key, 1);
    }

    /// <summary>Reads one document by its tenant-resolved complete primary key.</summary>
    public async Task<DynamoDbDocument<T>?> GetAsync(
        string logicalPartitionKey,
        DynamoDbKeyValue? sortKey,
        bool consistentRead = false,
        CancellationToken cancellationToken = default)
    {
        var key = ResolveKey(logicalPartitionKey, sortKey);
        var response = await _client.GetItemAsync(
            new GetItemRequest
            {
                TableName = _table.TableName,
                Key = CreateKeyAttributes(key),
                ConsistentRead = consistentRead
            },
            cancellationToken).ConfigureAwait(false);

        if (response.Item is null || response.Item.Count == 0)
            return null;

        var version = ReadVersion(response.Item);
        var documentAttributes = new Dictionary<string, AttributeValue>(response.Item, StringComparer.Ordinal);
        documentAttributes.Remove(_table.PartitionKeyAttributeName);
        if (_table.SortKeyAttributeName is not null)
            documentAttributes.Remove(_table.SortKeyAttributeName);
        documentAttributes.Remove(_table.VersionAttributeName);

        var value = _serializer.Deserialize(documentAttributes);
        if (value is null)
            throw new InvalidOperationException("The DynamoDB document serializer returned null for a persisted item.");

        return new DynamoDbDocument<T>(value, key, version);
    }

    /// <summary>Replaces the complete document only when its persisted version matches the expected version.</summary>
    public async Task<DynamoDbDocument<T>> ReplaceAsync(
        string logicalPartitionKey,
        DynamoDbKeyValue? sortKey,
        long expectedVersion,
        T value,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(value);
        ValidateExpectedVersion(expectedVersion);
        var nextVersion = checked(expectedVersion + 1);
        var key = ResolveKey(logicalPartitionKey, sortKey);
        var request = new PutItemRequest
        {
            TableName = _table.TableName,
            Item = CreateItem(value, key, nextVersion),
            ConditionExpression = "#version = :expectedVersion",
            ExpressionAttributeNames = new Dictionary<string, string>
            {
                ["#version"] = _table.VersionAttributeName
            },
            ExpressionAttributeValues = new Dictionary<string, AttributeValue>
            {
                [":expectedVersion"] = new() { N = expectedVersion.ToString(CultureInfo.InvariantCulture) }
            }
        };

        try
        {
            await _client.PutItemAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (ConditionalCheckFailedException exception)
        {
            throw CreateConcurrencyException("replace", exception);
        }

        return new DynamoDbDocument<T>(value, key, nextVersion);
    }

    /// <summary>Deletes one document only when its persisted version matches the expected version.</summary>
    public async Task DeleteAsync(
        string logicalPartitionKey,
        DynamoDbKeyValue? sortKey,
        long expectedVersion,
        CancellationToken cancellationToken = default)
    {
        ValidateExpectedVersion(expectedVersion);
        var key = ResolveKey(logicalPartitionKey, sortKey);
        var request = new DeleteItemRequest
        {
            TableName = _table.TableName,
            Key = CreateKeyAttributes(key),
            ConditionExpression = "#version = :expectedVersion",
            ExpressionAttributeNames = new Dictionary<string, string>
            {
                ["#version"] = _table.VersionAttributeName
            },
            ExpressionAttributeValues = new Dictionary<string, AttributeValue>
            {
                [":expectedVersion"] = new() { N = expectedVersion.ToString(CultureInfo.InvariantCulture) }
            }
        };

        try
        {
            await _client.DeleteItemAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (ConditionalCheckFailedException exception)
        {
            throw CreateConcurrencyException("delete", exception);
        }
    }

    private DynamoDbItemKey ResolveKey(string logicalPartitionKey, DynamoDbKeyValue? sortKey)
    {
        if ((_table.SortKeyAttributeName is null) != (sortKey is null))
        {
            throw new ArgumentException(
                _table.SortKeyAttributeName is null
                    ? "A sort key was supplied for a table without a sort key."
                    : "A sort key is required by the configured DynamoDB table.",
                nameof(sortKey));
        }

        return _keyResolver.Resolve(logicalPartitionKey, sortKey);
    }

    private Dictionary<string, AttributeValue> CreateItem(T value, DynamoDbItemKey key, long version)
    {
        var serialized = _serializer.Serialize(value)
            ?? throw new InvalidOperationException("The DynamoDB document serializer returned a null attribute dictionary.");

        if (serialized.Any(pair => pair.Value is null))
            throw new InvalidOperationException("The DynamoDB document serializer returned a null AttributeValue.");

        var reservedNames = new HashSet<string>(StringComparer.Ordinal)
        {
            _table.PartitionKeyAttributeName,
            _table.VersionAttributeName
        };
        if (_table.SortKeyAttributeName is not null)
            reservedNames.Add(_table.SortKeyAttributeName);

        var collision = serialized.Keys.FirstOrDefault(reservedNames.Contains);
        if (collision is not null)
        {
            throw new InvalidOperationException(
                $"The document serializer cannot write provider-reserved DynamoDB attribute '{collision}'.");
        }

        var item = new Dictionary<string, AttributeValue>(serialized, StringComparer.Ordinal)
        {
            [_table.PartitionKeyAttributeName] = new() { S = key.PartitionKey },
            [_table.VersionAttributeName] = new() { N = version.ToString(CultureInfo.InvariantCulture) }
        };

        if (_table.SortKeyAttributeName is not null && key.SortKey is not null)
            item[_table.SortKeyAttributeName] = ToAttributeValue(key.SortKey);

        return item;
    }

    private Dictionary<string, AttributeValue> CreateKeyAttributes(DynamoDbItemKey key)
    {
        var attributes = new Dictionary<string, AttributeValue>(StringComparer.Ordinal)
        {
            [_table.PartitionKeyAttributeName] = new() { S = key.PartitionKey }
        };

        if (_table.SortKeyAttributeName is not null && key.SortKey is not null)
            attributes[_table.SortKeyAttributeName] = ToAttributeValue(key.SortKey);

        return attributes;
    }

    private static AttributeValue ToAttributeValue(DynamoDbKeyValue value)
        => value.Kind switch
        {
            DynamoDbKeyValueKind.String => new AttributeValue { S = value.StringValue },
            DynamoDbKeyValueKind.Number => new AttributeValue { N = value.NumberValue },
            DynamoDbKeyValueKind.Binary => new AttributeValue { B = new MemoryStream(value.GetBinaryValue(), writable: false) },
            _ => throw new ArgumentOutOfRangeException(nameof(value), value.Kind, "Unsupported DynamoDB key value kind.")
        };

    private long ReadVersion(IReadOnlyDictionary<string, AttributeValue> item)
    {
        if (!item.TryGetValue(_table.VersionAttributeName, out var versionAttribute)
            || string.IsNullOrWhiteSpace(versionAttribute.N)
            || !long.TryParse(versionAttribute.N, NumberStyles.None, CultureInfo.InvariantCulture, out var version)
            || version <= 0)
        {
            throw new InvalidOperationException(
                $"The DynamoDB item in table '{_table.TableName}' has no valid '{_table.VersionAttributeName}' version attribute.");
        }

        return version;
    }

    private static void ValidateExpectedVersion(long expectedVersion)
    {
        if (expectedVersion <= 0)
            throw new ArgumentOutOfRangeException(nameof(expectedVersion), "A persisted DynamoDB document version must be positive.");

        if (expectedVersion == long.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(expectedVersion), "The DynamoDB document version cannot be incremented beyond Int64.MaxValue.");
    }

    private DynamoDbConcurrencyException CreateConcurrencyException(string operation, Exception exception)
        => new(
            $"The DynamoDB document could not be {operation}d because its persisted version does not match the expected version. The item may be missing or have been changed by another writer.",
            exception);
}
