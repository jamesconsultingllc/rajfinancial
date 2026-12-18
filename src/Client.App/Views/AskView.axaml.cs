using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using RajFinancial.Client.App.ViewModels;

namespace RajFinancial.Client.App.Views;

/// <summary>
/// Ask chat panel — submits a question to <c>POST /api/ai/ask</c> and shows the
/// answer with its citations. Hosted in the shell's dockable Ask panel.
/// </summary>
public partial class AskView : UserControl
{
    /// <summary>Initializes a new instance of <see cref="AskView"/>.</summary>
    public AskView()
    {
        InitializeComponent();

        // Tunnel so we see Enter before the multi-line TextBox turns it into a newline.
        QuestionTextBox.AddHandler(KeyDownEvent, OnQuestionKeyDown, RoutingStrategies.Tunnel);
    }

    /// <summary>Puts the cursor in the question box (called when the panel opens).</summary>
    public void FocusQuestion()
    {
        QuestionTextBox.Focus();
        QuestionTextBox.CaretIndex = QuestionTextBox.Text?.Length ?? 0;
    }

    private void OnQuestionKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            e.Handled = true;
            Submit();
        }
    }

    private void OnSuggestionClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Content: string text } && DataContext is AiAskViewModel vm)
        {
            vm.Question = text;
            Submit();
        }
    }

    private void Submit()
    {
        if (DataContext is AiAskViewModel vm && vm.AskCommand.CanExecute(null))
        {
            vm.AskCommand.Execute(null);
        }
    }
}
