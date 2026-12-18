# Franz.Common.DynamoDB

> Native AWS DynamoDB client integration for Franz.Common applications.

## Overview

Franz.Common.DynamoDB provides the AWS SDK V4 low-level DynamoDB client and standard dependency-injection registration for .NET 10 applications. It establishes a provider boundary without introducing relational persistence abstractions or coupling to other database providers.

## Current capability boundary

The initial DDB-01 checkpoint provides AWS SDK V4 client registration only. It deliberately does not yet expose document repositories, key conventions, tenant-key resolution, transactions, batch helpers, table provisioning or object-mapping abstractions. Those capabilities will be introduced only after their behavior is specified by tests in subsequent bounded checkpoints.

The package uses the AWS SDK low-level **IAmazonDynamoDB** client. It does not depend on Entity Framework Core, MongoDB, Azure Cosmos DB or Franz messaging packages.

## Installation

```bash
dotnet add package Franz.Common.DynamoDB
```

## Registration

Configure the standard AWS configuration section and register the client:

```csharp
using Franz.Common.DynamoDB.Extensions;

builder.Services.AddFranzDynamoDb(builder.Configuration);
```

Example local configuration for ExtendDB:

```json
{
  "AWS": {
    "Region": "us-east-1",
    "ServiceURL": "http://localhost:18080",
    "AccessKey": "AKIAIOSFODNN7EXAMPLE",
    "SecretKey": "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY"
  }
}
```

The example credentials are seeded by ExtendDB's development image. They are not AWS credentials and must never be used against an AWS account. Do not commit real credentials. In AWS environments, use the standard SDK credential provider chain and omit the local ServiceURL override.

The AWS SDK integration registers service clients as singletons. AWS clients are thread-safe and intended to be reused. Do not construct a new AmazonDynamoDBClient per request.

## Local integration testing

The test project uses Testcontainers with the version-pinned ExtendDB development image. ExtendDB speaks the DynamoDB wire protocol and verifies AWS Signature Version 4 requests. The fixture binds its HTTP port to a dynamically assigned host port and uses in-memory SQLite storage so every test starts with an empty database.

ExtendDB is a DynamoDB-compatible local development and test adapter, not the managed DynamoDB service. It has documented behavioral differences and is not sufficient evidence for every AWS production guarantee. A separately gated AWS contract suite will be considered for service semantics that the local adapter cannot validate.

The development image serves plain HTTP and does not provide production access control. Use it only on an isolated local/container network and never as a production service or on a shared network.

## Architecture and roadmap

See [DynamoDB Provider Architecture](../../Docs/Architecture/dynamodb-provider.md) for package boundaries, local testing limitations, future native DynamoDB semantics, tenant isolation constraints and the TDD checkpoint sequence.

## License

MIT
