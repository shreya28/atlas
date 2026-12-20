using Atlas.SharedKernel.Results;

namespace Atlas.UnitTests;

public class ResultTests
{
    [Fact]
    public void Success_exposes_value()
    {
        Result<int> result = 42;
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(42);
    }

    [Fact]
    public void Failure_exposes_error_and_hides_value()
    {
        Result<int> result = Error.NotFound("trips.not_found", "No such trip.");
        result.IsSuccess.Should().BeFalse();
        result.Error!.Code.Should().Be("trips.not_found");
        var read = () => result.Value;
        read.Should().Throw<InvalidOperationException>().WithMessage("*trips.not_found*");
    }

    [Fact]
    public void Match_routes_to_the_right_branch()
    {
        Result<string> ok = "a";
        Result<string> bad = Error.Conflict("x", "y");
        ok.Match(v => v + "!", e => e.Code).Should().Be("a!");
        bad.Match(v => v, e => e.Code).Should().Be("x");
    }
}
