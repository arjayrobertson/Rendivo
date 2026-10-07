using Rendivo.Domain.Common;

namespace Rendivo.Application.Abstractions.Messaging;

/// <summary>
/// Sends commands and queries to their handlers (decision #9). Every request is validated first; an invalid one
/// returns a <see cref="Validation.ValidationError"/> without reaching its handler.
/// </summary>
public interface IDispatcher
{
    Task<Result<TResponse>> Send<TResponse>(ICommand<TResponse> command, CancellationToken cancellationToken = default);

    Task<Result<TResponse>> Query<TResponse>(IQuery<TResponse> query, CancellationToken cancellationToken = default);
}
