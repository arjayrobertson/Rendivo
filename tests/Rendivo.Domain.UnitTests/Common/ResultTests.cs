using Rendivo.Domain.Common;

namespace Rendivo.Domain.UnitTests.Common;

public class ResultTests
{
    private static readonly Error SomeError = Error.NotFound("Thing.NotFound", "We couldn't find this thing.");

    [Fact]
    public void A_value_converts_to_a_successful_result()
    {
        Result<int> result = 42;

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBe(42);
        result.Error.ShouldBeNull();
    }

    [Fact]
    public void An_error_converts_to_a_failed_result()
    {
        Result<int> result = SomeError;

        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBe(SomeError);
    }

    [Fact]
    public void A_failed_result_has_no_value()
    {
        Result<int> result = SomeError;

        Should.Throw<InvalidOperationException>(() => result.Value).Message.ShouldContain("Thing.NotFound");
    }
}
