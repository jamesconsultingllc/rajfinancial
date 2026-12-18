// Copyright (c) RAJ Financial. All rights reserved.

namespace RajFinancial.Client.App.Controls;

using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

/// <summary>
/// Draws a Lucide icon geometry (see <c>Styles/Icons.axaml</c>) as a 2px round
/// stroke on Lucide's 24x24 grid, scaled to the control's size — the same look
/// as <c>lucide-react</c> in the web client. The stroke colour is
/// <see cref="TemplatedControl.Foreground"/>, so icons follow text colour.
/// </summary>
public class LucideIcon : TemplatedControl
{
    /// <summary>Defines the <see cref="Data"/> property.</summary>
    public static readonly StyledProperty<Geometry?> DataProperty =
        AvaloniaProperty.Register<LucideIcon, Geometry?>(nameof(Data));

    /// <summary>Icon geometry on a 24x24 grid, usually a <c>StaticResource</c> from Icons.axaml.</summary>
    public Geometry? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }
}
