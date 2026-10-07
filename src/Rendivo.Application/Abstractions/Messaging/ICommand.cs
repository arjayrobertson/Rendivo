using Rendivo.Domain.Common;

namespace Rendivo.Application.Abstractions.Messaging;

/// <summary>A request that changes state and returns a <typeparamref name="TResponse"/> when it succeeds.</summary>
public interface ICommand<TResponse>;

public interface ICommandHandler<in TCommand, TResponse>
    where TCommand : ICommand<TResponse>
{
    Task<Result<TResponse>> Handle(TCommand command, CancellationToken cancellationToken);
}
