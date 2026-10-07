using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Abstractions.Validation;
using Rendivo.Domain.Common;

namespace Rendivo.Application.UnitTests.Messaging;

public class DispatcherTests
{
    [Fact]
    public async Task An_invalid_command_returns_its_field_errors_without_reaching_the_handler()
    {
        var handler = new EchoHandler();
        var dispatcher = CreateDispatcher(handler);

        var result = await dispatcher.Send(new EchoCommand(""), TestContext.Current.CancellationToken);

        var error = result.Error.ShouldBeOfType<ValidationError>();
        error.Code.ShouldBe("Validation");
        error.Errors.ShouldContainKey(nameof(EchoCommand.Text));
        error.Errors[nameof(EchoCommand.Text)].ShouldBe(["Say something."]);
        handler.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task A_valid_command_returns_the_handlers_result()
    {
        var handler = new EchoHandler();
        var dispatcher = CreateDispatcher(handler);

        var result = await dispatcher.Send(new EchoCommand("hello"), TestContext.Current.CancellationToken);

        result.Value.ShouldBe("hello");
        handler.Calls.ShouldBe(1);
    }

    [Fact]
    public async Task Queries_are_validated_too()
    {
        var dispatcher = CreateDispatcher(new EchoHandler());

        var invalid = await dispatcher.Query(new LengthQuery(""), TestContext.Current.CancellationToken);
        var valid = await dispatcher.Query(new LengthQuery("four"), TestContext.Current.CancellationToken);

        invalid.Error.ShouldBeOfType<ValidationError>();
        valid.Value.ShouldBe(4);
    }

    [Fact]
    public void Every_command_and_query_has_exactly_one_handler()
    {
        var services = new ServiceCollection().AddApplication();
        var requests = typeof(DependencyInjection).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false })
            .SelectMany(type => type.GetInterfaces()
                .Where(contract => contract.IsGenericType
                    && (contract.GetGenericTypeDefinition() == typeof(ICommand<>) || contract.GetGenericTypeDefinition() == typeof(IQuery<>)))
                .Select(contract => (Request: type, Contract: contract)))
            .ToList();

        requests.ShouldNotBeEmpty();
        foreach (var (request, contract) in requests)
        {
            var handlerInterface = contract.GetGenericTypeDefinition() == typeof(ICommand<>)
                ? typeof(ICommandHandler<,>).MakeGenericType(request, contract.GetGenericArguments()[0])
                : typeof(IQueryHandler<,>).MakeGenericType(request, contract.GetGenericArguments()[0]);

            services.Count(descriptor => descriptor.ServiceType == handlerInterface)
                .ShouldBe(1, $"{request.Name} needs exactly one handler.");
        }
    }

    private static IDispatcher CreateDispatcher(EchoHandler handler) =>
        new ServiceCollection()
            .AddScoped<IDispatcher, Dispatcher>()
            .AddSingleton<ICommandHandler<EchoCommand, string>>(handler)
            .AddSingleton<IQueryHandler<LengthQuery, int>, LengthHandler>()
            .AddSingleton<IValidator<EchoCommand>, EchoValidator>()
            .AddSingleton<IValidator<LengthQuery>, LengthValidator>()
            .BuildServiceProvider()
            .CreateScope().ServiceProvider
            .GetRequiredService<IDispatcher>();

    public sealed record EchoCommand(string Text) : ICommand<string>;

    public sealed record LengthQuery(string Text) : IQuery<int>;

    private sealed class EchoHandler : ICommandHandler<EchoCommand, string>
    {
        public int Calls { get; private set; }

        public Task<Result<string>> Handle(EchoCommand command, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult<Result<string>>(command.Text);
        }
    }

    private sealed class LengthHandler : IQueryHandler<LengthQuery, int>
    {
        public Task<Result<int>> Handle(LengthQuery query, CancellationToken cancellationToken) =>
            Task.FromResult<Result<int>>(query.Text.Length);
    }

    private sealed class EchoValidator : AbstractValidator<EchoCommand>
    {
        public EchoValidator() => RuleFor(command => command.Text).NotEmpty().WithMessage("Say something.");
    }

    private sealed class LengthValidator : AbstractValidator<LengthQuery>
    {
        public LengthValidator() => RuleFor(query => query.Text).NotEmpty();
    }
}
