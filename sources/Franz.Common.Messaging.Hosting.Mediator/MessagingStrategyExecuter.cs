using System.Collections.Concurrent;
using Franz.Common.Errors;
using Franz.Common.Mediator;
using Franz.Common.Mediator.Dispatchers;
using Franz.Common.Mediator.Messages;
using Franz.Common.Messaging;
using Franz.Common.Messaging.Headers;
using Franz.Common.Messaging.Hosting.Delegating;
using Franz.Common.Messaging.Hosting.Executing;
using Franz.Common.Messaging.Messages;
using Franz.Common.Messaging.Manifest;
using Franz.Common.Serialization;

namespace Franz.Common.Messaging.Hosting.Mediator;

public class MessagingStrategyExecuter : IMessagingStrategyExecuter
{
  private static readonly ConcurrentDictionary<string, Type> ResolvedMessageTypes =
      new(StringComparer.Ordinal);
  private readonly IEnumerator<IAsyncMessageActionFilter> messagingFilters;
  private readonly IDispatcher dispatcher;
  private readonly IJsonSerializer jsonSerializer;

  private MessageActionExecutingContext messageActionExecutingContext = null!;
  private MessageActionExecutedContext messageActionExecutedContext = null!;
  private Func<Task> action = null!;

  public MessagingStrategyExecuter(
      IEnumerable<IAsyncMessageActionFilter> messagingFilters,
      IDispatcher dispatcher,
      IJsonSerializer jsonSerializer)
  {
    ArgumentNullException.ThrowIfNull(messagingFilters);
    ArgumentNullException.ThrowIfNull(dispatcher);
    ArgumentNullException.ThrowIfNull(jsonSerializer);

    this.messagingFilters = messagingFilters.GetEnumerator();
    this.dispatcher = dispatcher;
    this.jsonSerializer = jsonSerializer;
  }

  public Task<bool> CanExecuteAsync(Message message)
  {
    ArgumentNullException.ThrowIfNull(message);
    var result = message.Headers.ContainsKey(MessagingConstants.ClassName);
    return Task.FromResult(result);
  }

  public async Task ExecuteAsync(Message message)
  {
    ArgumentNullException.ThrowIfNull(message);
    messageActionExecutingContext = new MessageActionExecutingContext(message);
    messageActionExecutedContext = new MessageActionExecutedContext(message);
    action = async () => await Process(message);
    await Next().Invoke();

    if (messageActionExecutedContext.Exception != null)
      throw messageActionExecutedContext.Exception;
  }

  private MessageActionExecutionDelegate Next()
  {
    return new MessageActionExecutionDelegate(async () =>
    {
      try
      {
        if (messagingFilters.MoveNext())
          await messagingFilters.Current.OnActionExecutionAsync(messageActionExecutingContext, Next());
        else
          await action.Invoke();
      }
      catch (Exception ex)
      {
        messageActionExecutedContext.Exception = ex.GetBaseException();
      }

      return messageActionExecutedContext;
    });
  }

  private async Task Process(Message message)
  {
    var classMessage = GetParameter(message);

    switch (classMessage)
    {
      case IIntegrationEvent integrationEvent:
        await dispatcher.PublishNotificationAsync(
            (INotification)integrationEvent,
            errorHandling: DispatchingStrategies.NotificationErrorHandling.StopOnFirstFailure);
        break;

      case ICommand command:
        await dispatcher.SendAsync(command);
        break;

      case IQuery<object> query:
        await dispatcher.SendAsync(query);
        break;

      default:
        throw new TechnicalException(
            $"Unsupported message type. Must be {nameof(IIntegrationEvent)}, {nameof(ICommand)}, or {nameof(IQuery<object>)}");
    }
  }

  private object GetParameter(Message message)
  {
    var parameterType = GetParameterType(message);
    var json = message.Body ?? throw new TechnicalException("Message body is null");
    var result = jsonSerializer.Deserialize(json, parameterType)
                 ?? throw new TechnicalException("Failed to deserialize message body");
    return result;
  }

  private static Type GetParameterType(Message message)
  {
    var className = message.Headers.GetClassName();
    return ResolvedMessageTypes.GetOrAdd(className, ResolveParameterType);
  }

  private static Type ResolveParameterType(string className)
  {
    var matches = MessagingManifestRegistry.GetAll()
        .SelectMany(static manifest => manifest.KnownTypes)
        .Where(type =>
            string.Equals(type.FullName, className, StringComparison.Ordinal) ||
            string.Equals(type.AssemblyQualifiedName, className, StringComparison.Ordinal) ||
            string.Equals(HeaderNamer.GetEventClassName(type), className, StringComparison.Ordinal))
        .Distinct()
        .ToArray();

    return matches.Length switch
    {
      1 => matches[0],
      0 => throw new TechnicalException(
          $"Message type '{className}' could not be resolved from generated messaging manifests"),
      _ => throw new TechnicalException(
          $"Message type '{className}' is ambiguous in generated messaging manifests")
    };
  }
}