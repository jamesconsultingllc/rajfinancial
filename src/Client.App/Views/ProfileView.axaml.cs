using Avalonia.Controls;

namespace RajFinancial.Client.App.Views;

/// <summary>Profile tab view — read-only display of <c>/api/auth/me</c> data.</summary>
public partial class ProfileView : UserControl
{
    /// <summary>Initializes a new instance of <see cref="ProfileView"/>.</summary>
    public ProfileView()
    {
        InitializeComponent();
    }
}
