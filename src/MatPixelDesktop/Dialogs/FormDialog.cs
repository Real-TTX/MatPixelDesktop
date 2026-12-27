using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using MatDesktop;
using MatPixelDesktop.Controls;
using MatPixelDesktop.Core.Editor;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Dialogs;

/// <summary>What the editor asks, as a window. It stays until the editor has taken the answer or says that there is nothing to answer any more.</summary>
internal sealed class FormDialog : DialogWindow
{
    private readonly ToolOrders _orders;
    private readonly List<Button> _buttons = [];
    private readonly MatInfoBar _problem = new() { Margin = new Thickness(Edge, 14, Edge, 0) };
    private bool _isBusy, _isAnswered;

    public FormDialog(EditorForm form, ToolOrders orders) : base(form.Title, WidthOf(form))
    {
        (Form, _orders) = (form, orders);
        View = new FormView(form, orders, isDialog: true) { Margin = new Thickness(Edge, 0) };
        _problem.Hide();
        var other = (Button?)null;
        foreach (var item in form.Buttons)
        {
            var button = new Button { Content = item.Text, IsCancel = item.Id == "cancel", IsDefault = item is { Id: "ok", Look: not "danger" } }.Named(item.Text);
            if (item.Look is "main" or "danger") button.Theme = Ui.Theme(item.Look == "main" ? "MatButton.Primary" : "MatButton.Danger");
            button.Click += (_, _) => Press(item.Id);
            _buttons.Add(button);
            if (item.Id == "other") other = button;
        }
        var scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, MaxHeight = 560, Content = View };
        // Of the buttons at the right the one that does it is the last.
        Arrange(new StackPanel { Children = { scroll, _problem } }, [.. _buttons.Where(button => button != other).OrderBy(button => button.IsCancel ? 0 : 1)], other);
        Opened += (_, _) =>
        {
            if (View.First is { } first) first.Focus(Avalonia.Input.NavigationMethod.Tab);
        };
        Closing += (_, e) =>
        {
            // With its cross or Escape. The end of the program asks nobody.
            if (_isAnswered || e.CloseReason != WindowCloseReason.WindowClosing) return;
            e.Cancel = _isBusy;
            if (_isBusy) return;
            _isAnswered = true;
            _orders.PressIn(Form.Id, "cancel");
        };
    }

    public EditorForm Form { get; }
    public FormView View { get; }

    /// <summary>Somebody has closed it: until the editor has heard of that it does not come back.</summary>
    public bool IsAnswered => _isAnswered;

    public void Show(FormState state)
    {
        if (state.Id != Form.Id) return;
        _isBusy = state.Busy;
        foreach (var button in _buttons) button.IsEnabled = !_isBusy;
        View.IsEnabled = !_isBusy;
        View.Show(state);
        if (state.Problem.Length > 0) _problem.Show(state.Problem, MatInfoSeverity.Error);
        else _problem.Hide();
    }

    /// <summary>The editor has its answer.</summary>
    public void End()
    {
        _isAnswered = true;
        Close();
    }

    private void Press(string id)
    {
        if (_isBusy || _isAnswered) return;
        if (id == "cancel")
        {
            Close();
            return;
        }
        View.Flush();
        _orders.PressIn(Form.Id, id);
    }

    /// <summary>Three buttons need more room than two.</summary>
    private static double WidthOf(EditorForm form) => !form.Wide ? form.Buttons.Count > 2 ? 520 : 440 : form.Fields.Any(field => field.Kind == "keys") ? 820 : 640;
}

/// <summary>The questions of the editor, each a window above the one before.</summary>
/// <param name="canShow">The window shows the editor.</param>
internal sealed class FormDialogs(Window owner, ToolOrders orders, Func<bool> canShow)
{
    private readonly List<FormDialog> _open = [];
    private IReadOnlyList<EditorForm> _wanted = [];
    private Dictionary<string, FormState> _answers = [];

    public Window? Top => _open.LastOrDefault(dialog => dialog.IsVisible);

    public void Show(FormStack stack)
    {
        _wanted = stack.Dialogs;
        Settle();
    }

    public void Show(FormAnswers answers)
    {
        _answers = answers.Answers.ToDictionary(answer => answer.Id);
        Settle();
    }

    /// <summary>The page is gone, and its questions with it.</summary>
    public void Forget()
    {
        (_wanted, _answers) = ([], []);
        EndOthers();
    }

    /// <summary>Brings the windows up to what the editor has said last, when no order is on its way that would change it.</summary>
    public void Settle()
    {
        if (orders.IsWaiting) return;
        EndOthers();
        foreach (var form in _wanted)
        {
            if (!_answers.TryGetValue(form.Id, out var answer)) return;
            var dialog = _open.Find(dialog => dialog.Form.Id == form.Id);
            if (dialog is null)
            {
                if (!canShow()) return;
                dialog = new FormDialog(form, orders);
                dialog.Show(answer);
                var below = Top ?? owner;
                _open.Add(dialog);
                _ = dialog.ShowDialog(below);
            }
            else if (!dialog.IsAnswered) dialog.Show(answer);
        }
    }

    private void EndOthers()
    {
        // From the top: a window closes with the one it belongs to.
        foreach (var dialog in Enumerable.Reverse(_open).Where(dialog => _wanted.All(form => form.Id != dialog.Form.Id)).ToList())
        {
            _open.Remove(dialog);
            dialog.End();
        }
    }
}
