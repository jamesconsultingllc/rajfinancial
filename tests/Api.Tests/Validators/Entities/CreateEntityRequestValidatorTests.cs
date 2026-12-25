using AwesomeAssertions;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using RajFinancial.Api.Configuration;
using RajFinancial.Shared.Contracts.Entities;
using RajFinancial.Shared.Entities;

namespace RajFinancial.Api.Tests.Validators.Entities;

public class CreateEntityRequestValidatorTests
{
    [Theory]
    [InlineData(null, EntityErrorCodes.TypeRequired)]
    [InlineData(EntityType.Personal, null)]
    [InlineData((EntityType)(-1), EntityErrorCodes.TypeInvalid)]
    public async Task Type_distinguishes_missing_zero_and_undefined_values(EntityType? type, string? expectedCode)
    {
        using var provider = new ServiceCollection().AddApplicationValidators().BuildServiceProvider();
        using var scope = provider.CreateScope();
        var validator = scope.ServiceProvider.GetRequiredService<IValidator<CreateEntityRequest>>();
        var request = new CreateEntityRequest { Name = "Example", Type = type };

        var result = await validator.ValidateAsync(request);

        if (expectedCode is null)
            result.Errors.Should().BeEmpty();
        else
            result.Errors.Should().ContainSingle().Which.Should().BeEquivalentTo(new
            {
                PropertyName = nameof(request.Type), ErrorCode = expectedCode
            });
    }
}
