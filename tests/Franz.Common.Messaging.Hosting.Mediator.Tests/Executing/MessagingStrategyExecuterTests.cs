using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using Franz.Common.Errors;
using Franz.Common.Mediator;
using Franz.Common.Mediator.Dispatchers;
using Franz.Common.Mediator.Messages;
using Franz.Common.Messaging;
using Franz.Common.Messaging.Hosting.Delegating;
using Franz.Common.Messaging.Hosting.Mediator;
using Franz.Common.Messaging.Messages;
using Franz.Common.Messaging.Manifest;
using Franz.Common.Serialization;
using Franz.Common.Serialization.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Franz.Common.Messaging.Hosting.Mediator.Tests.Executing;

public sealed class MessagingStrategyExecuterTests
{
  static MessagingStrategyExecuterTests()
  {
    MessagingManifestRegistry.Register(
        typeof(TestCommand).Assembly,
        new MessagingManifest(
            destinations: null,
            subscriptions: null,
            knownTypes: new[]
            {
              typeof(TestCommand),
              typeof(TestIntegrationEvent),
              typeof(TestQuery),
              typeof(UnsupportedMessage),
              typeof(ManifestOnlyCommand)
            }));
  }

  [Fact]
  public async Task ExecuteAsync_DispatchesCommandThroughFranzDispatcher()
  {
    var dispatcher = new Mock<IDispatcher>(MockBehavior.Strict);
    dispatcher.Setup(value => value.SendAsync(It.IsAny<ICommand>(), It.IsAny<CancellationToken>()))
        .Returns(Task.CompletedTask);

    var executor = CreateExecutor(dispatcher.Object);
    var message = CreateMessage<TestCommand>("{\"value\":\"command-payload\"}");

    await executor.ExecuteAsync(message);

    dispatcher.Verify(value => value.SendAsync(It.IsAny<ICommand>(), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task ExecuteAsync_PublishesIntegrationEventAsNotification()
  {
    var dispatcher = new Mock<IDispatcher>(MockBehavior.Strict);
    dispatcher.Setup(value => value.PublishNotificationAsync(
            It.IsAny<INotification>(),
            It.IsAny<CancellationToken>(),
            It.IsAny<DispatchingStrategies.PublishStrategy>(),
            It.IsAny<DispatchingStrategies.NotificationErrorHandling>()))
        .Returns(Task.CompletedTask);

    var executor = CreateExecutor(dispatcher.Object);
    var message = CreateMessage<TestIntegrationEvent>("{\"value\":\"event-payload\"}");

    await executor.ExecuteAsync(message);

    dispatcher.Verify(value => value.PublishNotificationAsync(
        It.Is<INotification>(notification => notification.GetType() == typeof(TestIntegrationEvent)),
        It.IsAny<CancellationToken>(),
        It.IsAny<DispatchingStrategies.PublishStrategy>(),
        DispatchingStrategies.NotificationErrorHandling.StopOnFirstFailure), Times.Once);
  }

  [Fact]
  public async Task ExecuteAsync_DispatchesQueryThroughFranzDispatcher()
  {
    var dispatcher = new Mock<IDispatcher>(MockBehavior.Strict);
    dispatcher.Setup(value => value.SendAsync(It.IsAny<IQuery<object>>(), It.IsAny<CancellationToken>()))
        .ReturnsAsync(new object());

    var executor = CreateExecutor(dispatcher.Object);
    var message = CreateMessage<TestQuery>("{\"value\":\"query-payload\"}");

    await executor.ExecuteAsync(message);

    dispatcher.Verify(value => value.SendAsync(It.IsAny<IQuery<object>>(), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task ExecuteAsync_ThrowsTechnicalExceptionForUnsupportedMessageContract()
  {
    var dispatcher = new Mock<IDispatcher>(MockBehavior.Strict);
    var executor = CreateExecutor(dispatcher.Object);
    var message = CreateMessage<UnsupportedMessage>("{\"value\":\"unsupported\"}");

    var act = () => executor.ExecuteAsync(message);

    await act.Should().ThrowAsync<TechnicalException>().WithMessage("*Unsupported message type*");
    dispatcher.VerifyNoOtherCalls();
  }

  [Fact]
  public async Task ExecuteAsync_ThrowsTechnicalExceptionWhenBodyIsNull()
  {
    var dispatcher = new Mock<IDispatcher>(MockBehavior.Strict);
    var executor = CreateExecutor(dispatcher.Object);
    var message = CreateMessage<TestCommand>(null);

    var act = () => executor.ExecuteAsync(message);

    await act.Should().ThrowAsync<TechnicalException>().WithMessage("Message body is null");
    dispatcher.VerifyNoOtherCalls();
  }

  [Fact]
  public async Task ExecuteAsync_PropagatesSystemTextJsonMalformedPayloadFailure()
  {
    var dispatcher = new Mock<IDispatcher>(MockBehavior.Strict);
    var executor = CreateExecutor(dispatcher.Object);
    var message = CreateMessage<TestCommand>("}");

    var act = () => executor.ExecuteAsync(message);

    await act.Should().ThrowAsync<JsonException>();
    dispatcher.VerifyNoOtherCalls();
  }

  [Fact]
  public async Task ExecuteAsync_FailsWhenSourceGeneratedMetadataDoesNotContainRuntimeType()
  {
    var dispatcher = new Mock<IDispatcher>(MockBehavior.Strict);
    var executor = CreateExecutor(dispatcher.Object);
    var message = CreateMessage<ManifestOnlyCommand>("{\"value\":\"missing-metadata\"}");

    var act = () => executor.ExecuteAsync(message);

    await act.Should().ThrowAsync<NotSupportedException>();
    dispatcher.VerifyNoOtherCalls();
  }

  [Fact]
  public async Task ExecuteAsync_RejectsTypesNotPresentInGeneratedMessagingManifest()
  {
    var dispatcher = new Mock<IDispatcher>(MockBehavior.Strict);
    var executor = CreateExecutor(dispatcher.Object);
    var message = CreateMessage<UnregisteredCommand>("{\\"value\\":\\"not-registered\\"}");

    var act = () => executor.ExecuteAsync(message);

    await act.Should().ThrowAsync<TechnicalException>()
        .WithMessage("*generated messaging manifests*");
    dispatcher.VerifyNoOtherCalls();
  }

  [Fact]
  public async Task CanExecuteAsync_RequiresClassNameHeader()
  {
    var dispatcher = new Mock<IDispatcher>(MockBehavior.Strict);
    var executor = CreateExecutor(dispatcher.Object);

    (await executor.CanExecuteAsync(new Message("{}"))).Should().BeFalse();
    (await executor.CanExecuteAsync(CreateMessage<TestCommand>("{}"))).Should().BeTrue();
  }

  [Fact]
  public void AddSerializers_UsesApplicationSourceGeneratedContext()
  {
    var services = new ServiceCollection();
    services.AddSerializers(MessagingJsonContext.Default);

    using var provider = services.BuildServiceProvider();
    var serializer = provider.GetRequiredService<IJsonSerializer>();

    serializer.Deserialize("{\"value\":\"source-generated\"}", typeof(TestCommand))
        .Should().BeOfType<TestCommand>()
        .Which.Value.Should().Be("source-generated");
  }

  private static MessagingStrategyExecuter CreateExecutor(IDispatcher dispatcher)
      => new(Array.Empty<IAsyncMessageActionFilter>(), dispatcher, CreateSerializer());

  private static IJsonSerializer CreateSerializer()
      => new SystemTextJsonSerializer(Array.Empty<JsonConverter>(), MessagingJsonContext.Default);

  private static Message CreateMessage<TMessage>(string? body)
  {
    var message = new Message(body);
    message.Headers[MessagingConstants.ClassName] = [HeaderNamer.GetEventClassName(typeof(TMessage))];
    return message;
  }
}

public sealed record TestCommand(string Value) : ICommand;
public sealed record TestIntegrationEvent(string Value) : IIntegrationEvent;
public sealed record TestQuery(string Value) : IQuery<object>;
public sealed record UnsupportedMessage(string Value);
public sealed record UnregisteredCommand(string Value) : ICommand;
public sealed record ManifestOnlyCommand(string Value) : ICommand;

[JsonSerializable(typeof(TestCommand))]
[JsonSerializable(typeof(TestIntegrationEvent))]
[JsonSerializable(typeof(TestQuery))]
[JsonSerializable(typeof(UnsupportedMessage))]
internal partial class MessagingJsonContext : JsonSerializerContext
{
}
