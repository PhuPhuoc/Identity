using FluentValidation;
using Identity.Application.Behaviors;
using MediatR;
using Xunit;

namespace Identity.UnitTests;

public sealed class ValidationBehaviorTests
{
    [Fact]
    public async Task Handle_throws_when_a_validation_rule_fails()
    {
        var behavior = new ValidationBehavior<Ping, string>([new PingValidator()]);
        RequestHandlerDelegate<string> next = _ => Task.FromResult("ok");

        await Assert.ThrowsAsync<ValidationException>(
            () => behavior.Handle(new Ping(string.Empty), next, CancellationToken.None));
    }

    [Fact]
    public async Task Handle_calls_next_when_all_rules_pass()
    {
        var behavior = new ValidationBehavior<Ping, string>([new PingValidator()]);
        RequestHandlerDelegate<string> next = _ => Task.FromResult("ok");

        var response = await behavior.Handle(new Ping("value"), next, CancellationToken.None);

        Assert.Equal("ok", response);
    }

    public sealed record Ping(string Value) : IRequest<string>;

    private sealed class PingValidator : AbstractValidator<Ping>
    {
        public PingValidator() => RuleFor(request => request.Value).NotEmpty();
    }
}
