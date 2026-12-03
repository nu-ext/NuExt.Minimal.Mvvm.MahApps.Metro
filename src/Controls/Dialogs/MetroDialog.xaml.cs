using Minimal.Mvvm.Wpf;
using Presentation.Wpf;
using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MahApps.Metro.Controls.Dialogs;

/// <summary>
/// Interaction logic for MetroDialog.xaml
/// </summary>
public partial class MetroDialog
{
    #region Dependency Properties

    /// <summary>Identifies the <see cref="CommandsSource"/> dependency property.</summary>
    public static readonly DependencyProperty CommandsSourceProperty = DependencyProperty.Register(
        nameof(CommandsSource), typeof(IEnumerable), typeof(MetroDialog));

    /// <summary>
    /// Identifies the <see cref="ValidatesOnDataErrors"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty ValidatesOnDataErrorsProperty = DependencyProperty.Register(
        nameof(ValidatesOnDataErrors), typeof(bool), typeof(MetroDialog), new PropertyMetadata(false));

    /// <summary>
    /// Identifies the <see cref="ValidatesOnNotifyDataErrors"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty ValidatesOnNotifyDataErrorsProperty = DependencyProperty.Register(
        nameof(ValidatesOnNotifyDataErrors), typeof(bool), typeof(MetroDialog), new PropertyMetadata(false));

    #endregion

    private readonly TaskCompletionSource<UICommand?> _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public MetroDialog() : this(null, null)
    {
    }

    public MetroDialog(MetroWindow? parentWindow) : this(parentWindow, null)
    {
    }

    public MetroDialog(MetroDialogSettings? settings) : this(null, settings)
    {
    }

    public MetroDialog(MetroWindow? parentWindow, MetroDialogSettings? settings) : base(parentWindow, settings)
    {
        InitializeComponent();
    }

    #region UI Commands

    private UICommand? CancelCommand => CommandsSource?.Cast<UICommand>().FirstOrDefault(c => c.IsCancel);

    private UICommand? DefaultCommand => CommandsSource?.Cast<UICommand>().FirstOrDefault(c => c.IsDefault);

    #endregion

    #region Properties

    /// <summary>
    /// UI commands.
    /// </summary>
    public IEnumerable? CommandsSource
    {
        get => (IEnumerable?)GetValue(CommandsSourceProperty);
        set => SetValue(CommandsSourceProperty, value);
    }

    /// <summary>
    /// Gets or sets a value indicating whether the dialog should check for validation errors
    /// when closing. If true, the dialog will prevent closing if there are validation errors.
    /// This applies only if the ViewModel implements the <see cref="IDataErrorInfo"/> interface.
    /// </summary>
    public bool ValidatesOnDataErrors
    {
        get => (bool)GetValue(ValidatesOnDataErrorsProperty);
        set => SetValue(ValidatesOnDataErrorsProperty, value);
    }

    /// <summary>
    /// Gets or sets a value indicating whether the dialog should check for validation errors
    /// when closing. If true, the dialog will prevent closing if there are validation errors.
    /// This applies only if the ViewModel implements the <see cref="INotifyDataErrorInfo"/> interface.
    /// </summary>
    public bool ValidatesOnNotifyDataErrors
    {
        get => (bool)GetValue(ValidatesOnNotifyDataErrorsProperty);
        set => SetValue(ValidatesOnNotifyDataErrorsProperty, value);
    }

    #endregion

    #region Event Handlers

    private void OnButtonClick(object sender, RoutedEventArgs e)
    {
        // The pattern requires an enabled command: a disabled button does not click, and a manually
        // raised Click would otherwise resolve a command the user cannot press.
        if (e.OriginalSource is Button { DataContext: UICommand { IsEnabled: true } command })
        {
            if (command != DefaultCommand || !HasValidationErrors())
            {
                _tcs.TrySetResult(command);
            }
            e.Handled = true;
        }
    }

    private void OnKeyDownHandler(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape || e is { Key: Key.System, SystemKey: Key.F4 })
        {
            // The cancel button follows the same rule as the default one: a disabled button does not
            // click, so the command is not resolved and the key stays unhandled. Alt+F4 still closes the
            // window, because the system close is not a click.
            if (CancelCommand is { IsEnabled: false })
            {
                return;
            }

            _tcs.TrySetResult(CancelCommand);

            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            var result = DefaultCommand;
            if (e.OriginalSource is Button { DataContext: UICommand command })
            {
                result = command;
            }

            // Nothing to resolve when there is no default command or it is disabled: a disabled button
            // does not click, so Enter must not accept it either.
            if (result is { IsEnabled: true } && (result != DefaultCommand || !HasValidationErrors()))
            {
                _tcs.TrySetResult(result);
            }

            e.Handled = true;
        }
    }

    #endregion

    #region Methods

    private bool HasValidationErrors()
    {
        if (!ValidatesOnDataErrors && !ValidatesOnNotifyDataErrors)
        {
            return false;
        }
        var viewModel = ViewModelHelper.GetViewModelFromView(Content);
        return viewModel switch
        {
            IDataErrorInfo dataErrorInfo when ValidatesOnDataErrors && !string.IsNullOrEmpty(dataErrorInfo.Error) => true,
            INotifyDataErrorInfo notifyDataErrorInfo when ValidatesOnNotifyDataErrors && notifyDataErrorInfo.HasErrors => true,
            _ => false
        };
    }

    private Lifetime SubscribeMetroDialog()
    {
        var lifetime = new Lifetime()
#if DEBUG
                .SetDebugInfo()
#endif
            ;

        if (DialogSettings.CancellationToken.CanBeCanceled)
        {
            lifetime.AddDisposable(DialogSettings.CancellationToken.Register(() => _tcs.TrySetCanceled(), useSynchronizationContext: false));
        }

        if (DialogBottom != null && DialogButtons != null)
        {
            foreach (Button button in DependencyObjectExtensions/*do not change to avoid using TreeHelper*/.FindChildren<Button>(DialogButtons))
            {
                if (button.Command is null && button.DataContext is UICommand command)
                {
                    lifetime.AddBracket(() => button.Click += OnButtonClick, () => button.Click -= OnButtonClick);
                    lifetime.AddBracket(() => button.KeyDown += OnKeyDownHandler, () => button.KeyDown -= OnKeyDownHandler);
                }
            }
        }

        lifetime.AddBracket(() => KeyDown += OnKeyDownHandler, () => KeyDown -= OnKeyDownHandler);

        return lifetime;
    }

    /// <summary>
    /// Waits asynchronously until the user presses one of the dialog buttons (or cancels the dialog)
    /// and returns the selected command.
    /// </summary>
    /// <returns>
    /// The <see cref="UICommand"/> selected by the user, the cancel command when the dialog was dismissed,
    /// or <see langword="null"/> when there is no command to report.
    /// </returns>
    public async Task<UICommand?> WaitForButtonPressAsync()
    {
        using var subscription = SubscribeMetroDialog();

        // No ConfigureAwait(false): the subscription is disposed when the await completes, and it detaches
        // handlers from the dialog elements, which must happen on the UI thread.
        return await _tcs.Task;
    }

    #endregion
}
