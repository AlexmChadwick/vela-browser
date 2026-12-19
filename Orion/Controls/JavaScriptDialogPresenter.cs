using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Orion
{
    /// <summary>
    /// Shows a page's alert()/confirm()/prompt()/beforeunload dialogs with the
    /// app's PopupDialog; shared by both engines (they raise the same
    /// NativeWebView.JavaScriptDialogRequested). Dialogs from views that are
    /// not on screen are suppressed, like other browsers' background tabs.
    /// </summary>
    internal sealed class JavaScriptDialogPresenter
    {
        private readonly NativeWebView _webView;
        private readonly FrameworkElement _host;
        private readonly Func<bool> _isVisible;
        private readonly Dictionary<long, PopupDialog> _open = [];

        /// <param name="host">Element the dialog is shown over.</param>
        /// <param name="isVisible">True while the web view is on screen (foreground tab).</param>
        public static void Attach(NativeWebView webView, FrameworkElement host, Func<bool> isVisible) =>
            _ = new JavaScriptDialogPresenter(webView, host, isVisible);

        private JavaScriptDialogPresenter(NativeWebView webView, FrameworkElement host, Func<bool> isVisible)
        {
            _webView = webView;
            _host = host;
            _isVisible = isVisible;
            webView.JavaScriptDialogRequested += OnRequested;
            webView.JavaScriptDialogDismissed += OnDismissed;
        }

        private bool OnRequested(OrionBackend.JavaScriptDialogType type, string origin, string message,
            string defaultPrompt, long requestId)
        {
            if (!_isVisible())
                return false;
            // Called from inside an engine callback: show on the next tick.
            return _host.DispatcherQueue.TryEnqueue(() => _ = ShowAsync(type, origin, message, defaultPrompt, requestId));
        }

        private void OnDismissed(long requestId)
        {
            if (_open.Remove(requestId, out PopupDialog? dialog))
                dialog.Cancel();
        }

        internal static string TitleFor(OrionBackend.JavaScriptDialogType type, string origin)
        {
            if (type == OrionBackend.JavaScriptDialogType.BeforeUnload)
                return "Leave this page?";
            return string.IsNullOrWhiteSpace(origin) ? "This page says" : $"{origin} says";
        }

        private async Task ShowAsync(OrionBackend.JavaScriptDialogType type, string origin, string message,
            string defaultPrompt, long requestId)
        {
            var panel = new StackPanel { Spacing = 12 };
            TextBox? input = null;
            string text = type == OrionBackend.JavaScriptDialogType.BeforeUnload
                ? "Changes you made may not be saved."
                : message;
            panel.Children.Add(new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
            });
            if (type == OrionBackend.JavaScriptDialogType.Prompt)
            {
                input = new TextBox { Text = defaultPrompt, SelectionStart = 0, SelectionLength = defaultPrompt.Length };
                panel.Children.Add(input);
            }

            var dialog = new PopupDialog
            {
                Title = TitleFor(type, origin),
                DialogContent = panel,
            };
            switch (type)
            {
                case OrionBackend.JavaScriptDialogType.Alert:
                    dialog.CloseButtonText = "OK";
                    break;
                case OrionBackend.JavaScriptDialogType.BeforeUnload:
                    dialog.PrimaryButtonText = "Leave";
                    dialog.CloseButtonText = "Stay";
                    break;
                default:
                    dialog.PrimaryButtonText = "OK";
                    dialog.CloseButtonText = "Cancel";
                    break;
            }

            _open[requestId] = dialog;
            PopupDialogResult result = await dialog.ShowAsync(_host);
            _ = _open.Remove(requestId);

            // alert() has no cancel result, so any close counts as acknowledged.
            bool accept = result == PopupDialogResult.Primary
                || type == OrionBackend.JavaScriptDialogType.Alert;
            _webView.RespondToJavaScriptDialog(requestId, accept, input?.Text);
        }
    }
}
