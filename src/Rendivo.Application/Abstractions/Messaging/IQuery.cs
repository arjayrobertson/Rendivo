using Rendivo.Domain.Common;

namespace Rendivo.Application.Abstractions.Messaging;

/// <summary>A request that reads state without changing it.</summary>
public interface IQuery<TResponse>;

public interface IQueryHandler<in TQuery, TResponse>
    where TQuery : IQuery<TResponse>
{
    Task<Result<TResponse>> Handle(TQuery query, CancellationToken cancellationToken);
}
