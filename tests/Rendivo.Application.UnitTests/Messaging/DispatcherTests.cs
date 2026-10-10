using System.Diagnostics;
using System.Diagnostics.Metrics;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Abstractions.Telemetry;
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
    [Trait("Rule", "OBS-001")]
    [Trait("Rule", "OBS-003")]
    public async Task Each_command_and_query_is_a_span_and_its_duration_and_outcome_a_metric()
    {
        var services = CreateServices(new EchoHandler());
        using var durations = new MetricCollector<double>(
            services.GetRequiredService<IMeterFactory>(), RendivoTelemetry.Name, RendivoMetrics.UseCaseDuration);
        var spans = new List<Activity>();
        using var listener = ListenTo(spans);
        var dispatcher = services.CreateScope().ServiceProvider.GetRequiredService<IDispatcher>();
        using var parent = new Activity("test").Start();

        await dispatcher.Send(new EchoCommand("hello"), TestContext.Current.CancellationToken);
        await dispatcher.Query(new LengthQuery(""), TestContext.Current.CancellationToken);

        var ours = spans.Where(span => span.TraceId == parent.TraceId).ToList();
        ours.Select(span => span.DisplayName).ShouldBe(["Echo", "Length"]);
        ours[0].GetTagItem(RendivoTelemetry.Attributes.UseCaseKind).ShouldBe("command");
        ours[0].GetTagItem(RendivoTelemetry.Attributes.ErrorType).ShouldBeNull();
        ours[1].GetTagItem(RendivoTelemetry.Attributes.UseCaseKind).ShouldBe("query");
        ours[1].GetTagItem(RendivoTelemetry.Attributes.ErrorType).ShouldBe("Validation");
        ours.ShouldAllBe(span => span.Status == ActivityStatusCode.Unset);

        var measurements = durations.GetMeasurementSnapshot();
        measurements.Count.ShouldBe(2);
        measurements[0].Tags[RendivoTelemetry.Attributes.UseCase].ShouldBe("Echo");
        measurements[0].Tags.ShouldNotContainKey(RendivoTelemetry.Attributes.ErrorType);
        measurements[1].Tags[RendivoTelemetry.Attributes.UseCase].ShouldBe("Length");
        measurements[1].Tags[RendivoTelemetry.Attributes.ErrorType].ShouldBe("Validation");
        measurements.ShouldAllBe(measurement => measurement.Value >= 0);
    }

    [Fact]
    [Trait("Rule", "OBS-001")]
    public async Task A_command_that_throws_is_an_error_span()
    {
        var services = CreateServices(new EchoHandler { Throws = true });
        var spans = new List<Activity>();
        using var listener = ListenTo(spans);
        var dispatcher = services.CreateScope().ServiceProvider.GetRequiredService<IDispatcher>();
        using var parent = new Activity("test").Start();

        await Should.ThrowAsync<InvalidOperationException>(() => dispatcher.Send(new EchoCommand("hello"), TestContext.Current.CancellationToken));

        var span = spans.Where(span => span.TraceId == parent.TraceId).ShouldHaveSingleItem();
        span.Status.ShouldBe(ActivityStatusCode.Error);
        span.GetTagItem(RendivoTelemetry.Attributes.ErrorType).ShouldBe(typeof(InvalidOperationException).FullName);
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
        CreateServices(handler).CreateScope().ServiceProvider.GetRequiredService<IDispatcher>();

    private static ServiceProvider CreateServices(EchoHandler handler) =>
        new ServiceCollection()
            .AddMetrics()
            .AddSingleton<RendivoMetrics>()
            .AddScoped<IDispatcher, Dispatcher>()
            .AddSingleton<ICommandHandler<EchoCommand, string>>(handler)
            .AddSingleton<IQueryHandler<LengthQuery, int>, LengthHandler>()
            .AddSingleton<IValidator<EchoCommand>, EchoValidator>()
            .AddSingleton<IValidator<LengthQuery>, LengthValidator>()
            .BuildServiceProvider();

    /// <summary>Records the spans of Rendivo's activity source; tests keep those of their own trace.</summary>
    private static ActivityListener ListenTo(List<Activity> spans)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == RendivoTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = span =>
            {
                lock (spans)
                {
                    spans.Add(span);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    public sealed record EchoCommand(string Text) : ICommand<string>;

    public sealed record LengthQuery(string Text) : IQuery<int>;

    private sealed class EchoHandler : ICommandHandler<EchoCommand, string>
    {
        public int Calls { get; private set; }

        public bool Throws { get; init; }

        public Task<Result<string>> Handle(EchoCommand command, CancellationToken cancellationToken)
        {
            Calls++;
            if (Throws)
            {
                throw new InvalidOperationException("The handler failed.");
            }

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
