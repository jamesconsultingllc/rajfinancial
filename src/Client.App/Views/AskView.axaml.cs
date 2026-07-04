using Avalonia.Controls;

namespace RajFinancial.Client.App.Views;

/// <summary>Ask tab view — submits a question to <c>POST /api/ai/ask</c> and renders the response.</summary>
public partial class AskView : UserControl
{
    /// <summary>Initializes a new instance of <see cref="AskView"/>.</summary>
    public AskView()
    {
        InitializeComponent();
    }
}
