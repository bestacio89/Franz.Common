using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Franz.Common.DynamoDB.Batch;
using Franz.Common.DynamoDB.Documents;
using Franz.Common.DynamoDB.Exceptions;
using Franz.Common.DynamoDB.Keys;
using Franz.Common.DynamoDB.Queries;
using Franz.Common.DynamoDB.Tenancy;
using Franz.Common.DynamoDB.Transactions;

namespace Franz.Common.DynamoDB.Repositories;

/// <summary>Provides tenant-scoped point persistence with conditional optimistic concurrency.</summary>
public sealed class DynamoDbDocumentRepository<T>
{
    private readonly IAmazonDynamoDB _client;
    private readonly DynamoDbTenantKeyResolver _keyResolver;
    private readonly DynamoDbTableDefinition _table;
    private readonly IDynamoDbDocumentSerializer<T> _serializer;
    private readonly DynamoDbContinuationTokenProtector? _continuationTokenProtector;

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

    /// <summary>Creates a document repository with authenticated query pagination enabled.</summary>
    public DynamoDbDocumentRepository(
        IAmazonDynamoDB client,
        DynamoDbTenantKeyResolver keyResolver,
        DynamoDbTableDefinition table,
        IDynamoDbDocumentSerializer<T> serializer,
        IDynamoDbContinuationTokenKeyProvider continuationTokenKeyProvider)
        : this(client, keyResolver, table, serializer)
    {
        ArgumentNullException.ThrowIfNull(continuationTokenKeyProvider);
        _continuationTokenProtector = new DynamoDbContinuationTokenProtector(continuationTokenKeyProvider);
    }

    /// <summary>Executes one tenant-scoped base-table Query page.</summary>
    public async Task<DynamoDbQueryPage<T>> QueryAsync(
        DynamoDbQueryRequest query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (_continuationTokenProtector is null)
            throw new InvalidOperationException("Query pagination requires an IDynamoDbContinuationTokenKeyProvider. Use the repository constructor that accepts a continuation-token key provider.");

        if (query.SortKeyCondition is not null && _table.SortKeyAttributeName is null)
            throw new ArgumentException("A sort-key condition cannot be used with a table that has no sort key.", nameof(query));

        var resolvedKey = _keyResolver.Resolve(query.LogicalPartitionKey);
        var fingerprint = CreateQueryFingerprint(query, resolvedKey.PartitionKey);
        IReadOnlyDictionary<string, AttributeValue>? exclusiveStartKey = null;
        if (query.ContinuationToken is not null)
        {
            exclusiveStartKey = await _continuationTokenProtector.UnprotectAsync(
                query.ContinuationToken, fingerprint, cancellationToken).ConfigureAwait(false);
        }

        var names = new Dictionary<string, string>(query.ExpressionAttributeNames, StringComparer.Ordinal)
        {
            ["#__franz_pk"] = _table.PartitionKeyAttributeName
        };
        var values = query.ExpressionAttributeValues.ToDictionary(
            pair => pair.Key,
            pair => CloneAttributeValue(pair.Value),
            StringComparer.Ordinal);
        values[":__franz_pk"] = new AttributeValue { S = resolvedKey.PartitionKey };
        var keyCondition = new StringBuilder("#__franz_pk = :__franz_pk");

        if (query.SortKeyCondition is not null)
        {
            names["#__franz_sk"] = _table.SortKeyAttributeName!;
            var condition = query.SortKeyCondition;
            var lowerValue = ToAttributeValue(condition.LowerBound);
            values[":__franz_sk_lower"] = lowerValue;
            keyCondition.Append(" AND ");
            keyCondition.Append(condition.Operator switch
            {
                DynamoDbSortKeyOperator.Equal => "#__franz_sk = :__franz_sk_lower",
                DynamoDbSortKeyOperator.LessThan => "#__franz_sk < :__franz_sk_lower",
                DynamoDbSortKeyOperator.LessThanOrEqual => "#__franz_sk <= :__franz_sk_lower",
                DynamoDbSortKeyOperator.GreaterThan => "#__franz_sk > :__franz_sk_lower",
                DynamoDbSortKeyOperator.GreaterThanOrEqual => "#__franz_sk >= :__franz_sk_lower",
                DynamoDbSortKeyOperator.Between => "#__franz_sk BETWEEN :__franz_sk_lower AND :__franz_sk_upper",
                DynamoDbSortKeyOperator.BeginsWith => "begins_with(#__franz_sk, :__franz_sk_lower)",
                _ => throw new ArgumentOutOfRangeException(nameof(query), condition.Operator, "Unsupported DynamoDB sort-key operator.")
            });

            if (condition.UpperBound is not null)
                values[":__franz_sk_upper"] = ToAttributeValue(condition.UpperBound);
        }

        if (query.ExpressionAttributeNames.ContainsKey("#__franz_pk")
            || query.ExpressionAttributeNames.ContainsKey("#__franz_sk")
            || query.ExpressionAttributeValues.ContainsKey(":__franz_pk")
            || query.ExpressionAttributeValues.ContainsKey(":__franz_sk_lower")
            || query.ExpressionAttributeValues.ContainsKey(":__franz_sk_upper"))
        {
            throw new ArgumentException("Filter expression aliases cannot use reserved provider-generated placeholders.", nameof(query));
        }

        var request = new QueryRequest
        {
            TableName = _table.TableName,
            KeyConditionExpression = keyCondition.ToString(),
            FilterExpression = query.FilterExpression,
            ExpressionAttributeNames = names,
            ExpressionAttributeValues = values,
            ExclusiveStartKey = exclusiveStartKey is null
                ? null
                : exclusiveStartKey.ToDictionary(pair => pair.Key, pair => CloneAttributeValue(pair.Value), StringComparer.Ordinal),
            Limit = query.PageSize,
            ScanIndexForward = query.ScanIndexForward,
            ConsistentRead = query.ConsistentRead
        };

        var response = await _client.QueryAsync(request, cancellationToken).ConfigureAwait(false);
        var responseItems = response.Items ?? [];
        var documents = new List<DynamoDbDocument<T>>(responseItems.Count);
        foreach (var item in responseItems)
        {
            if (!item.TryGetValue(_table.PartitionKeyAttributeName, out var partitionKeyAttribute)
                || !string.Equals(partitionKeyAttribute.S, resolvedKey.PartitionKey, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The DynamoDB Query response contained an item outside the resolved tenant partition.");
            }

            var version = ReadVersion(item);
            var documentAttributes = new Dictionary<string, AttributeValue>(item, StringComparer.Ordinal);
            documentAttributes.Remove(_table.PartitionKeyAttributeName);
            DynamoDbKeyValue? sortKey = null;
            if (_table.SortKeyAttributeName is not null)
            {
                if (!documentAttributes.Remove(_table.SortKeyAttributeName, out var sortKeyAttribute))
                    throw new InvalidOperationException("The DynamoDB Query response omitted the configured table sort-key attribute.");
                sortKey = FromAttributeValue(sortKeyAttribute);
            }

            documentAttributes.Remove(_table.VersionAttributeName);
            var value = _serializer.Deserialize(documentAttributes)
                ?? throw new InvalidOperationException("The DynamoDB document serializer returned null for a queried item.");
            documents.Add(new DynamoDbDocument<T>(value, new DynamoDbItemKey(resolvedKey.PartitionKey, sortKey), version));
        }

        string? continuationToken = null;
        if (response.LastEvaluatedKey is { Count: > 0 })
        {
            continuationToken = await _continuationTokenProtector.ProtectAsync(
                response.LastEvaluatedKey, fingerprint, cancellationToken).ConfigureAwait(false);
        }

        return new DynamoDbQueryPage<T>(documents, continuationToken);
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

    /// <summary>Executes one atomic native DynamoDB transaction for the configured table and current tenant.</summary>
    public async Task TransactWriteAsync(
        DynamoDbTransactionRequest<T> request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var transactionItems = new List<TransactWriteItem>(request.Operations.Count);
        var targetIdentities = new HashSet<string>(StringComparer.Ordinal);

        foreach (var operation in request.Operations)
        {
            var key = ResolveKey(operation.LogicalPartitionKey, operation.SortKey);
            var identity = CreateItemIdentity(key);
            if (!targetIdentities.Add(identity))
            {
                throw new ArgumentException(
                    "A DynamoDB transaction cannot target the same item more than once.",
                    nameof(request));
            }

            transactionItems.Add(operation.Kind switch
            {
                DynamoDbTransactionOperationKind.Create => CreateTransactionPut(operation, key),
                DynamoDbTransactionOperationKind.Replace => CreateTransactionReplace(operation, key),
                DynamoDbTransactionOperationKind.Delete => CreateTransactionDelete(operation, key),
                DynamoDbTransactionOperationKind.ConditionCheck => CreateTransactionConditionCheck(operation, key),
                _ => throw new ArgumentOutOfRangeException(nameof(request), operation.Kind, "Unsupported DynamoDB transaction operation.")
            });
        }

        var awsRequest = new TransactWriteItemsRequest
        {
            TransactItems = transactionItems,
            ClientRequestToken = request.ClientRequestToken
        };

        // Preserve native TransactionCanceledException and its ordered CancellationReasons.
        // DynamoDB owns atomicity, conflict classification and ClientRequestToken idempotency.
        await _client.TransactWriteItemsAsync(awsRequest, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Executes one explicitly unconditional, non-atomic batch delete request.</summary>
    public async Task<DynamoDbBatchDeleteResult> BatchDeleteAsync(
        DynamoDbBatchDeleteRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var operationsByIdentity = new Dictionary<string, DynamoDbBatchDeleteOperation>(StringComparer.Ordinal);
        var writeRequests = new List<WriteRequest>(request.Operations.Count);

        foreach (var operation in request.Operations)
        {
            var key = ResolveKey(operation.LogicalPartitionKey, operation.SortKey);
            var identity = CreateItemIdentity(key);
            if (!operationsByIdentity.TryAdd(identity, operation))
            {
                throw new ArgumentException(
                    "A DynamoDB batch delete contains a duplicate physical item target.",
                    nameof(request));
            }

            writeRequests.Add(new WriteRequest
            {
                DeleteRequest = new DeleteRequest
                {
                    Key = CreateKeyAttributes(key)
                }
            });
        }

        var response = await _client.BatchWriteItemAsync(
            new BatchWriteItemRequest
            {
                RequestItems = new Dictionary<string, List<WriteRequest>>(StringComparer.Ordinal)
                {
                    [_table.TableName] = writeRequests
                }
            },
            cancellationToken).ConfigureAwait(false);

        var unprocessedOperations = new List<DynamoDbBatchDeleteOperation>();
        if (response.UnprocessedItems is { Count: > 0 } unprocessedItems)
        {
            if (unprocessedItems.Keys.Any(tableName => !string.Equals(tableName, _table.TableName, StringComparison.Ordinal)))
            {
                throw new InvalidOperationException("The DynamoDB batch response contained unprocessed items for an unexpected table.");
            }

            if (unprocessedItems.TryGetValue(_table.TableName, out var unprocessedWrites))
            {
                foreach (var write in unprocessedWrites)
                {
                    if (write?.DeleteRequest?.Key is null || write.PutRequest is not null)
                    {
                        throw new InvalidOperationException("The DynamoDB batch-delete response contained an unexpected write operation.");
                    }

                    var identity = CreateItemIdentityFromAttributes(write.DeleteRequest.Key);
                    if (!operationsByIdentity.TryGetValue(identity, out var operation))
                    {
                        throw new InvalidOperationException("The DynamoDB batch-delete response contained an unrequested item key.");
                    }

                    if (unprocessedOperations.Contains(operation))
                    {
                        throw new InvalidOperationException("The DynamoDB batch-delete response repeated an unprocessed item key.");
                    }

                    unprocessedOperations.Add(operation);
                }
            }
        }

        return new DynamoDbBatchDeleteResult(request.Operations.Count, unprocessedOperations);
    }

    private TransactWriteItem CreateTransactionPut(
        DynamoDbTransactionOperation<T> operation,
        DynamoDbItemKey key)
    {
        var value = operation.Value
            ?? throw new InvalidOperationException("A DynamoDB transaction Create operation requires a document value.");

        return new TransactWriteItem
        {
            Put = new Put
            {
                TableName = _table.TableName,
                Item = CreateItem(value, key, version: 1),
                ConditionExpression = "attribute_not_exists(#__franz_pk)",
                ExpressionAttributeNames = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["#__franz_pk"] = _table.PartitionKeyAttributeName
                }
            }
        };
    }

    private TransactWriteItem CreateTransactionReplace(
        DynamoDbTransactionOperation<T> operation,
        DynamoDbItemKey key)
    {
        var value = operation.Value
            ?? throw new InvalidOperationException("A DynamoDB transaction Replace operation requires a document value.");
        var expectedVersion = operation.ExpectedVersion
            ?? throw new InvalidOperationException("A DynamoDB transaction Replace operation requires an expected version.");
        ValidateExpectedVersion(expectedVersion);

        return new TransactWriteItem
        {
            Put = new Put
            {
                TableName = _table.TableName,
                Item = CreateItem(value, key, checked(expectedVersion + 1)),
                ConditionExpression = "#__franz_version = :__franz_expected_version",
                ExpressionAttributeNames = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["#__franz_version"] = _table.VersionAttributeName
                },
                ExpressionAttributeValues = new Dictionary<string, AttributeValue>(StringComparer.Ordinal)
                {
                    [":__franz_expected_version"] = new() { N = expectedVersion.ToString(CultureInfo.InvariantCulture) }
                }
            }
        };
    }

    private TransactWriteItem CreateTransactionDelete(
        DynamoDbTransactionOperation<T> operation,
        DynamoDbItemKey key)
    {
        var expectedVersion = operation.ExpectedVersion
            ?? throw new InvalidOperationException("A DynamoDB transaction Delete operation requires an expected version.");
        ValidateExpectedVersion(expectedVersion);

        return new TransactWriteItem
        {
            Delete = new Delete
            {
                TableName = _table.TableName,
                Key = CreateKeyAttributes(key),
                ConditionExpression = "#__franz_version = :__franz_expected_version",
                ExpressionAttributeNames = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["#__franz_version"] = _table.VersionAttributeName
                },
                ExpressionAttributeValues = new Dictionary<string, AttributeValue>(StringComparer.Ordinal)
                {
                    [":__franz_expected_version"] = new() { N = expectedVersion.ToString(CultureInfo.InvariantCulture) }
                }
            }
        };
    }

    private TransactWriteItem CreateTransactionConditionCheck(
        DynamoDbTransactionOperation<T> operation,
        DynamoDbItemKey key)
    {
        ValidateConditionCheckPlaceholders(operation);

        return new TransactWriteItem
        {
            ConditionCheck = new ConditionCheck
            {
                TableName = _table.TableName,
                Key = CreateKeyAttributes(key),
                ConditionExpression = operation.ConditionExpression,
                ExpressionAttributeNames = operation.ExpressionAttributeNames.Count == 0
                    ? null
                    : operation.ExpressionAttributeNames.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal),
                ExpressionAttributeValues = operation.ExpressionAttributeValues.Count == 0
                    ? null
                    : operation.ExpressionAttributeValues.ToDictionary(
                        pair => pair.Key,
                        pair => CloneAttributeValue(pair.Value),
                        StringComparer.Ordinal)
            }
        };
    }

    private static void ValidateConditionCheckPlaceholders(DynamoDbTransactionOperation<T> operation)
    {
        if (operation.ExpressionAttributeNames.ContainsKey("#__franz_pk")
            || operation.ExpressionAttributeNames.ContainsKey("#__franz_version")
            || operation.ExpressionAttributeValues.ContainsKey(":__franz_expected_version"))
        {
            throw new ArgumentException(
                "A DynamoDB transaction condition check cannot use provider-reserved expression placeholders.",
                nameof(operation));
        }

        if (operation.ExpressionAttributeValues.Any(pair => pair.Value is null))
            throw new ArgumentException("A DynamoDB transaction condition check cannot contain null AttributeValue instances.", nameof(operation));
    }

    private string CreateItemIdentity(DynamoDbItemKey key)
    {
        var builder = new StringBuilder();
        AppendFingerprintPart(builder, key.PartitionKey);
        AppendFingerprintPart(builder, _table.SortKeyAttributeName is null || key.SortKey is null
            ? string.Empty
            : FingerprintKeyValue(key.SortKey));
        return builder.ToString();
    }

    private string CreateItemIdentityFromAttributes(IReadOnlyDictionary<string, AttributeValue> attributes)
    {
        if (!attributes.TryGetValue(_table.PartitionKeyAttributeName, out var partitionKey)
            || partitionKey.S is null)
        {
            throw new InvalidOperationException("The DynamoDB batch response omitted the configured partition-key attribute.");
        }

        DynamoDbKeyValue? sortKey = null;
        if (_table.SortKeyAttributeName is not null)
        {
            if (!attributes.TryGetValue(_table.SortKeyAttributeName, out var sortKeyAttribute))
                throw new InvalidOperationException("The DynamoDB batch response omitted the configured sort-key attribute.");
            sortKey = FromAttributeValue(sortKeyAttribute);
        }

        return CreateItemIdentity(new DynamoDbItemKey(partitionKey.S, sortKey));
    }

    private string CreateQueryFingerprint(DynamoDbQueryRequest query, string physicalPartitionKey)
    {
        var builder = new StringBuilder();
        AppendFingerprintPart(builder, _table.TableName);
        AppendFingerprintPart(builder, _table.PartitionKeyAttributeName);
        AppendFingerprintPart(builder, _table.SortKeyAttributeName ?? string.Empty);
        AppendFingerprintPart(builder, physicalPartitionKey);
        AppendFingerprintPart(builder, query.PageSize.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(builder, query.ScanIndexForward ? "1" : "0");
        AppendFingerprintPart(builder, query.ConsistentRead ? "1" : "0");
        AppendFingerprintPart(builder, query.FilterExpression ?? string.Empty);

        if (query.SortKeyCondition is not null)
        {
            AppendFingerprintPart(builder, query.SortKeyCondition.Operator.ToString());
            AppendFingerprintPart(builder, FingerprintKeyValue(query.SortKeyCondition.LowerBound));
            AppendFingerprintPart(builder, query.SortKeyCondition.UpperBound is null
                ? string.Empty
                : FingerprintKeyValue(query.SortKeyCondition.UpperBound));
        }

        foreach (var pair in query.ExpressionAttributeNames.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            AppendFingerprintPart(builder, pair.Key);
            AppendFingerprintPart(builder, pair.Value);
        }

        foreach (var pair in query.ExpressionAttributeValues.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            AppendFingerprintPart(builder, pair.Key);
            AppendFingerprintPart(builder, FingerprintAttributeValue(pair.Value));
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    private static void AppendFingerprintPart(StringBuilder builder, string value)
    {
        builder.Append(value.Length.ToString(CultureInfo.InvariantCulture));
        builder.Append(':');
        builder.Append(value);
        builder.Append(';');
    }

    private static string FingerprintKeyValue(DynamoDbKeyValue value)
        => value.Kind switch
        {
            DynamoDbKeyValueKind.String => $"S:{value.StringValue}",
            DynamoDbKeyValueKind.Number => $"N:{value.NumberValue}",
            DynamoDbKeyValueKind.Binary => $"B:{Convert.ToBase64String(value.GetBinaryValue())}",
            _ => throw new ArgumentOutOfRangeException(nameof(value), value.Kind, "Unsupported DynamoDB key value kind.")
        };

    private static string FingerprintAttributeValue(AttributeValue value)
    {
        if (value.S is not null) return $"S:{value.S}";
        if (value.N is not null) return $"N:{value.N}";
        if (value.B is not null) return $"B:{Convert.ToBase64String(value.B.ToArray())}";
        if (value.BOOL.HasValue) return $"BOOL:{value.BOOL.Value}";
        if (value.NULL.HasValue) return $"NULL:{value.NULL.Value}";
        if (value.SS is not null) return $"SS:{string.Join("|", value.SS.Order(StringComparer.Ordinal))}";
        if (value.NS is not null) return $"NS:{string.Join("|", value.NS.Order(StringComparer.Ordinal))}";
        if (value.BS is not null) return $"BS:{string.Join("|", value.BS.Select(stream => Convert.ToBase64String(stream.ToArray())).Order(StringComparer.Ordinal))}";
        if (value.L is not null) return $"L:[{string.Join("|", value.L.Select(FingerprintAttributeValue))}]";
        if (value.M is not null) return $"M:{{{string.Join("|", value.M.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key}={FingerprintAttributeValue(pair.Value)}"))}}}";
        throw new ArgumentException("A filter expression contains an empty or unsupported DynamoDB AttributeValue.", nameof(value));
    }

    private static AttributeValue CloneAttributeValue(AttributeValue value)
        => new()
        {
            S = value.S,
            N = value.N,
            B = value.B is null ? null : new MemoryStream(value.B.ToArray(), writable: false),
            BOOL = value.BOOL,
            NULL = value.NULL,
            SS = value.SS is null ? null : [.. value.SS],
            NS = value.NS is null ? null : [.. value.NS],
            BS = value.BS is null ? null : value.BS.Select(stream => new MemoryStream(stream.ToArray(), writable: false)).ToList(),
            L = value.L is null ? null : value.L.Select(CloneAttributeValue).ToList(),
            M = value.M is null ? null : value.M.ToDictionary(pair => pair.Key, pair => CloneAttributeValue(pair.Value), StringComparer.Ordinal)
        };

    private static DynamoDbKeyValue FromAttributeValue(AttributeValue value)
    {
        if (value.S is not null) return DynamoDbKeyValue.FromString(value.S);
        if (value.N is not null) return DynamoDbKeyValue.FromNumber(value.N);
        if (value.B is not null) return DynamoDbKeyValue.FromBinary(value.B.ToArray());
        throw new InvalidOperationException("The DynamoDB query returned an unsupported primary sort-key scalar.");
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
