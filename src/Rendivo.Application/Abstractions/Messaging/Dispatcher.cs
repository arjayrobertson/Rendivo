using System.Collections.Concurrent;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Rendivo.Application.Abstractions.Notifications;
using Rendivo.Application.Abstractions.Validation;
using Rendivo.Domain.Common;

namespace Rendivo.Application.Abstractions.Messaging;

/// <summary>
/// Finds the handler for a request's runtime type through a small invoker that is built once per request type,
/// so the call site stays <c>dispatcher.Send(new RegisterTenantCommand(...))</c> with the response type inferred.
/// </summary>
internal sealed class Dispatcher(IServiceProvider services) : IDispatcher
{
    public Task<Result<TResponse>> Send<TResponse>(ICommand<TResponse> command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var invoker = Invokers<TResponse>.Cache.GetOrAdd(
            command.GetType(),
            static type => Invokers<TResponse>.Create(typeof(CommandInvoker<,>), type));

        return invoker.Invoke(command, services, cancellationToken);
    }

    public Task<Result<TResponse>> Query<TResponse>(IQuery<TResponse> query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var invoker = Invokers<TResponse>.Cache.GetOrAdd(
            query.GetType(),
            static type => Invokers<TResponse>.Create(typeof(QueryInvoker<,>), type));

        return invoker.Invoke(query, services, cancellationToken);
    }

    private static async Task<ValidationError?> ValidateAsync<TRequest>(
        TRequest request,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var validators = services.GetServices<IValidator<TRequest>>().ToArray();
        if (validators.Length == 0)
        {
            return null;
        }

        var context = new ValidationContext<TRequest>(request);
        var failures = new List<FluentValidation.Results.ValidationFailure>();
        foreach (var validator in validators)
        {
            var result = await validator.ValidateAsync(context, cancellationToken);
            failures.AddRange(result.Errors);
        }

        return failures.Count == 0 ? null : ValidationError.From(failures);
    }

    private static class Invokers<TResponse>
    {
        public static readonly ConcurrentDictionary<Type, RequestInvoker<TResponse>> Cache = new();

        public static RequestInvoker<TResponse> Create(Type openInvokerType, Type requestType) =>
            (RequestInvoker<TResponse>)Activator.CreateInstance(openInvokerType.MakeGenericType(requestType, typeof(TResponse)))!;
    }

    private abstract class RequestInvoker<TResponse>
    {
        public abstract Task<Result<TResponse>> Invoke(object request, IServiceProvider services, CancellationToken cancellationToken);
    }

    private sealed class CommandInvoker<TCommand, TResponse> : RequestInvoker<TResponse>
        where TCommand : ICommand<TResponse>
    {
        public override async Task<Result<TResponse>> Invoke(object request, IServiceProvider services, CancellationToken cancellationToken)
        {
            var command = (TCommand)request;
            if (await ValidateAsync(command, services, cancellationToken) is { } invalid)
            {
                return invalid;
            }

            var handler = services.GetRequiredService<ICommandHandler<TCommand, TResponse>>();
            var result = await handler.Handle(command, cancellationToken);

            // What the command saved for customers goes out now, even if the client has gone; a send that fails is
            // retried in the background (NTF-003).
            if (services.GetService<INotificationOutbox>() is { } outbox)
            {
                await outbox.SendSavedAsync(CancellationToken.None);
            }

            return result;
        }
    }

    private sealed class QueryInvoker<TQuery, TResponse> : RequestInvoker<TResponse>
        where TQuery : IQuery<TResponse>
    {
        public override async Task<Result<TResponse>> Invoke(object request, IServiceProvider services, CancellationToken cancellationToken)
        {
            var query = (TQuery)request;
            if (await ValidateAsync(query, services, cancellationToken) is { } invalid)
            {
                return invalid;
            }

            var handler = services.GetRequiredService<IQueryHandler<TQuery, TResponse>>();
            return await handler.Handle(query, cancellationToken);
        }
    }
}
