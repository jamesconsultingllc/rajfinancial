using AwesomeAssertions;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using RajFinancial.Api.Configuration;
using RajFinancial.Shared.Contracts.Entities;
using RajFinancial.Shared.Entities;

namespace RajFinancial.Api.Tests.Validators.Entities;

public class CreateEntityRoleRequestValidatorTests
{
    [Theory]
    [InlineData(null, EntityErrorCodes.RoleTypeRequired)]
    [InlineData(EntityRoleType.Owner, null)]
    [InlineData((EntityRoleType)(-1), EntityErrorCodes.RoleTypeRequired)]
    public async Task RoleType_distinguishes_missing_zero_and_undefined_values(EntityRoleType? type, string? expectedCode)
    {
        using var provider = new ServiceCollection().AddApplicationValidators().BuildServiceProvider();
        using var scope = provider.CreateScope();
        var validator = scope.ServiceProvider.GetRequiredService<IValidator<CreateEntityRoleRequest>>();
        var request = new CreateEntityRoleRequest { ContactId = Guid.NewGuid(), RoleType = type };

        var result = await validator.ValidateAsync(request);

        if (expectedCode is null)
            result.Errors.Should().BeEmpty();
        else
            result.Errors.Should().ContainSingle().Which.Should().BeEquivalentTo(new
            {
                PropertyName = nameof(request.RoleType), ErrorCode = expectedCode
            });
    }
}
