// Copyright (c) RAJ Financial. All rights reserved.

namespace RajFinancial.Client.App.Converters;

using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;

/// <summary>
/// Resolves an icon resource key (for example <c>"IconSettings"</c>) to its
/// <see cref="Geometry"/> from the application resources. Lets view-models name
/// an icon without referencing Avalonia types.
/// </summary>
public sealed class ResourceKeyToGeometryConverter : IValueConverter
{
    /// <summary>Shared instance for use with <c>x:Static</c>.</summary>
    public static readonly ResourceKeyToGeometryConverter Instance = new();

    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string key
            && Application.Current is { } app
            && app.TryGetResource(key, app.ActualThemeVariant, out var resource)
            && resource is Geometry geometry)
        {
            return geometry;
        }

        return null;
    }

    /// <inheritdoc />
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
