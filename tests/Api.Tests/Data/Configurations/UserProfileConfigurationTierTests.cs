using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using RajFinancial.Api.Data;
using RajFinancial.Shared.Entities.Users;

namespace RajFinancial.Api.Tests.Data.Configurations;

/// <summary>
///     Verifies the EF Core model for <see cref="UserProfile.SubscriptionTier" />:
///     stored as a string column ('Free' / 'Premium'), max length 16, required,
///     defaulting to 'Premium'. Guards against silent regressions to the
///     enum-as-int storage that would break tier-name queries in the DB.
/// </summary>
public sealed class UserProfileConfigurationTierTests
{
    [Fact]
    public void SubscriptionTier_modeled_as_required_string_with_premium_default_and_max_length_16()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite("DataSource=:memory:")
            .Options;
        using var ctx = new ApplicationDbContext(options);

        var entity = ctx.Model.FindEntityType(typeof(UserProfile));
        entity.Should().NotBeNull();

        var prop = entity!.FindProperty(nameof(UserProfile.SubscriptionTier));
        prop.Should().NotBeNull();
        prop!.ClrType.Should().Be(typeof(SubscriptionTier));
        prop.IsNullable.Should().BeFalse("SubscriptionTier is required — every row must carry a tier");
        prop.GetMaxLength().Should().Be(16);
        prop.GetDefaultValue().Should().Be(SubscriptionTier.Premium,
            "missing rows must default to Premium (most-permissive) per the rate-limit fallback contract");

        // Stored as the string name, not as the int enum value, so dashboards
        // and ad-hoc queries can read 'Free' / 'Premium' directly. The relational
        // type mapping resolves HasConversion<string>() into a string-typed
        // value converter on the type mapping.
        var typeMapping = prop.FindTypeMapping();
        typeMapping.Should().NotBeNull();
        typeMapping!.Converter.Should().NotBeNull(
            "HasConversion<string>() must register a value converter so enum values persist as their string name");
        typeMapping.Converter!.ProviderClrType.Should().Be(typeof(string));
    }
}
