using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.Extensions.NETCore.Setup;
using Amazon.Runtime;
using Franz.Common.DynamoDB.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Franz.Common.DynamoDB.AotSmokeTest;

internal static class DynamoDbAotSmoke
{
    public static async Task<int> RunAsync()
    {
        if (!VerifyManualSerializer())
            return 1;

        if (!VerifyGeneratedSerializer())
            return 2;

        return await VerifyDynamoDbClientAsync().ConfigureAwait(false);
    }

    private static bool VerifyManualSerializer()
    {
        var serializer = new AotManualDocumentSerializer();
        var source = new AotManualDocument("manual-order-42", 7);
        var attributes = serializer.Serialize(source);
        var restored = serializer.Deserialize(attributes);

        return string.Equals(restored.Id, source.Id, StringComparison.Ordinal)
            && restored.Revision == source.Revision;
    }

    private static bool VerifyGeneratedSerializer()
    {
        var serializer = new AotGeneratedOrderDynamoDbDocumentSerializer();
        var source = new AotGeneratedOrder("generated-order-42")
        {
            Address = new AotGeneratedAddress("Toulouse"),
            LineItems = ["item-1", "item-2"],
            Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["source"] = "aot-smoke",
                ["classification"] = "medical"
            },
            Tags = new HashSet<string>(StringComparer.Ordinal)
            {
                "priority",
                "validated"
            },
            Payment = new AotCardPayment("1234")
        };

        var attributes = serializer.Serialize(source);
        var restored = serializer.Deserialize(attributes);

        return string.Equals(restored.OrderId, source.OrderId, StringComparison.Ordinal)
            && string.Equals(restored.Address.City, source.Address.City, StringComparison.Ordinal)
            && restored.LineItems.SequenceEqual(source.LineItems, StringComparer.Ordinal)
            && restored.Metadata.Count == source.Metadata.Count
            && restored.Metadata.All(pair =>
                source.Metadata.TryGetValue(pair.Key, out var value)
                && string.Equals(value, pair.Value, StringComparison.Ordinal))
            && restored.Tags.SetEquals(source.Tags)
            && restored.Payment is AotCardPayment { LastFourDigits: "1234" };
    }

    private static async Task<int> VerifyDynamoDbClientAsync()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();

        var endpoint = (IPEndPoint)listener.LocalEndpoint;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var serverTask = RespondToListTablesAsync(listener, timeout.Token);

        try
        {
            using var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["AWS:Region"] = "us-east-1",
                    ["AWS:ServiceURL"] = $"http://127.0.0.1:{endpoint.Port}"
                })
                .Build();

            var awsOptions = configuration.GetAWSOptions();
            awsOptions.Credentials = new BasicAWSCredentials(
                "AKIAIOSFODNN7EXAMPLE",
                "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY");

            var services = new ServiceCollection();
            services.AddFranzDynamoDb(configuration);
            services.RemoveAll<AWSOptions>();
            services.AddDefaultAWSOptions(awsOptions);

            using var provider = services.BuildServiceProvider();
            var firstClient = provider.GetRequiredService<IAmazonDynamoDB>();
            var secondClient = provider.GetRequiredService<IAmazonDynamoDB>();

            if (!ReferenceEquals(firstClient, secondClient))
                return 3;

            var response = await firstClient.ListTablesAsync(
                new ListTablesRequest(),
                timeout.Token).ConfigureAwait(false);

            await serverTask.ConfigureAwait(false);
            return response.TableNames is { Count: 0 } ? 0 : 4;
        }
        finally
        {
            listener.Stop();
            timeout.Cancel();

            try
            {
                await serverTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (SocketException)
            {
            }
        }
    }

    private static async Task RespondToListTablesAsync(
        TcpListener listener,
        CancellationToken cancellationToken)
    {
        using var client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
        await using var stream = client.GetStream();

        await ReadCompleteRequestAsync(stream, cancellationToken).ConfigureAwait(false);

        const string responseBody = "{\"TableNames\":[]}";
        var body = Encoding.UTF8.GetBytes(responseBody);
        var headers = Encoding.ASCII.GetBytes(
            "HTTP/1.1 200 OK\r\n"
            + "Content-Type: application/x-amz-json-1.0\r\n"
            + "x-amzn-RequestId: franz-dynamodb-aot-smoke\r\n"
            + "Content-Length: " + body.Length.ToString(CultureInfo.InvariantCulture) + "\r\n"
            + "Connection: close\r\n\r\n");

        await stream.WriteAsync(headers, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task ReadCompleteRequestAsync(
        NetworkStream stream,
        CancellationToken cancellationToken)
    {
        using var request = new MemoryStream();
        var buffer = new byte[4096];
        var headerLength = -1;
        var contentLength = -1;

        while (true)
        {
            var bytesRead = await stream.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (bytesRead == 0)
                throw new EndOfStreamException("The DynamoDB SDK closed the local smoke connection before sending a complete request.");

            request.Write(buffer, 0, bytesRead);
            var received = checked((int)request.Length);

            if (headerLength < 0)
            {
                headerLength = FindHeaderTerminator(request.GetBuffer(), received);
                if (headerLength >= 0)
                {
                    var headers = Encoding.ASCII.GetString(request.GetBuffer(), 0, headerLength);
                    contentLength = ReadContentLength(headers);
                }
            }

            if (headerLength >= 0 && received >= headerLength + 4 + contentLength)
                return;
        }
    }

    private static int FindHeaderTerminator(byte[] buffer, int length)
    {
        for (var index = 0; index <= length - 4; index++)
        {
            if (buffer[index] == 13
                && buffer[index + 1] == 10
                && buffer[index + 2] == 13
                && buffer[index + 3] == 10)
            {
                return index;
            }
        }

        return -1;
    }

    private static int ReadContentLength(string headers)
    {
        foreach (var line in headers.Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
        {
            const string prefix = "Content-Length:";
            if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && int.TryParse(
                    line.AsSpan(prefix.Length).Trim(),
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var contentLength))
            {
                return contentLength;
            }
        }

        throw new InvalidDataException("The AWS SDK smoke request did not include a valid Content-Length header.");
    }
}
