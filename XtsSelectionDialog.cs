using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace XTS_Revit_Suite
{
    /// <summary>
    /// Diálogo de selección estilo Cyberpunk con ListBox.
    /// Permite seleccionar un item de una lista con soporte para descripción/conteo.
    /// </summary>
    public class XtsSelectionDialog : Window
    {
        public string SelectedValue { get; private set; }
        public bool Confirmed { get; private set; }

        public XtsSelectionDialog(string title, Dictionary<string, string> items)
        {
            Confirmed = false;
            SelectedValue = null;

            // Window setup
            this.Title = title;
            this.Width = 500;
            this.Height = 400;
            this.WindowStyle = WindowStyle.None;
            this.AllowsTransparency = true;
            this.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2c3e50"));
            this.Topmost = true;
            this.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            this.BorderThickness = new Thickness(1);
            this.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#34495e"));
            this.Padding = new Thickness(20);

            // Container
            var stack = new StackPanel();

            // Header
            var header = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 10) };
            var titleLabel = new TextBlock
            {
                Text = title.ToUpper(),
                Foreground = Brushes.Cyan,
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                FontFamily = new FontFamily("Segoe UI")
            };
            var closeBtn = new Button
            {
                Content = "✕",
                Width = 20,
                Height = 20,
                Background = Brushes.Transparent,
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            closeBtn.Click += (s, e) => { Confirmed = false; this.Close(); };

            DockPanel.SetDock(titleLabel, Dock.Left);
            DockPanel.SetDock(closeBtn, Dock.Right);
            header.Children.Add(titleLabel);
            header.Children.Add(closeBtn);
            stack.Children.Add(header);

            // ListBox
            var listBox = new ListBox
            {
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1a252f")),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#34495e")),
                BorderThickness = new Thickness(1),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 12,
                Margin = new Thickness(0, 0, 0, 15),
                Height = 280
            };

            // Populate items
            foreach (var item in items)
            {
                var listItem = new ListBoxItem
                {
                    Content = item.Key + (string.IsNullOrEmpty(item.Value) ? "" : " (" + item.Value + ")"),
                    Foreground = Brushes.White,
                    Padding = new Thickness(8, 6, 8, 6),
                    Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1a252f"))
                };
                // Hover effect
                listItem.MouseEnter += (s, e) =>
                    listItem.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#34495e"));
                listItem.MouseLeave += (s, e) =>
                    listItem.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1a252f"));

                listBox.Items.Add(listItem);
            }

            stack.Children.Add(listBox);

            // Buttons
            var btnPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            var btnOk = CreateStyledButton("SELECCIONAR", true);
            var btnCancel = CreateStyledButton("CANCELAR", false);

            btnOk.Click += (s, e) =>
            {
                if (listBox.SelectedItem != null)
                {
                    var content = ((ListBoxItem)listBox.SelectedItem).Content.ToString();
                    // Extract key from "key (value)" format
                    int paren = content.IndexOf(" (");
                    SelectedValue = paren > 0 ? content.Substring(0, paren) : content;
                    Confirmed = true;
                    this.Close();
                }
            };

            btnCancel.Click += (s, e) => { Confirmed = false; this.Close(); };

            btnPanel.Children.Add(btnOk);
            btnPanel.Children.Add(btnCancel);
            stack.Children.Add(btnPanel);

            this.Content = new Border { Child = stack, Padding = new Thickness(20) };

            // Drag support
            this.MouseDown += (s, e) =>
            {
                if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
                    this.DragMove();
            };
        }

        private Button CreateStyledButton(string text, bool isPrimary)
        {
            var btn = new Button
            {
                Content = text,
                Padding = new Thickness(15, 6, 15, 6),
                Margin = new Thickness(5, 0, 0, 0),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(isPrimary ? "#1abc9c" : "#34495e")),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            return btn;
        }

        /// <summary>
        /// Muestra el diálogo y retorna el valor seleccionado.
        /// Items: Dictionary&lt;key, description&gt;. Si description es null/empty, no se muestra.
        /// Retorna null si se cancela.
        /// </summary>
        public static string Show(string title, Dictionary<string, string> items)
        {
            if (items == null || items.Count == 0) return null;

            var dialog = new XtsSelectionDialog(title, items);
            dialog.ShowDialog();
            return dialog.Confirmed ? dialog.SelectedValue : null;
        }
    }
}
