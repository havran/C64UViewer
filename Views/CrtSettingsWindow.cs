using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using C64UViewer.Services;
using C64UViewer.ViewModels;

namespace C64UViewer.Views;

public sealed class CrtSettingsWindow : Window
{
    public CrtSettingsWindow(MainWindowViewModel viewModel)
    {
        Title = "CRT Settings";
        Width = 340;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var enabled = new CheckBox { Content = "Scanlines", IsChecked = viewModel.ScanlinesEnabled };
        var label = new TextBlock();
        var glowEnabled = new CheckBox { Content = "Screen glow", IsChecked = viewModel.GlowEnabled };
        var glowLabel = new TextBlock();
        var glow = new Slider
        {
            Minimum = 0, Maximum = 100, Value = viewModel.GlowStrength,
            TickFrequency = 1, IsSnapToTickEnabled = true
        };
        var strength = new Slider
        {
            Minimum = 0, Maximum = 70, Value = viewModel.ScanlineStrength,
            TickFrequency = 1, IsSnapToTickEnabled = true
        };
        void UpdateLabel()
        {
            strength.IsEnabled = enabled.IsChecked == true;
            label.Text = $"Scanline strength ({strength.Value:0}%)";
            glow.IsEnabled = glowEnabled.IsChecked == true;
            glowLabel.Text = $"Glow strength ({glow.Value:0}%)";
        }
        enabled.IsCheckedChanged += (_, _) => UpdateLabel();
        strength.ValueChanged += (_, _) => UpdateLabel();
        glowEnabled.IsCheckedChanged += (_, _) => UpdateLabel();
        glow.ValueChanged += (_, _) => UpdateLabel();
        UpdateLabel();

        string palettePath = viewModel.PaletteFile;
        uint[]? palette = null;
        bool paletteChanged = false;
        var paletteLabel = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var loadPalette = new Button { Content = "Load .vpl..." };
        var autoPalette = new Button { Content = "Automatic" };
        var readPalette = new Button
        {
            Content = "Read active palette from C64U",
            IsEnabled = UltimateRestClient.BuildBaseUri(viewModel.C64uHost) != null
        };
        bool readFromDevice = false;
        ToolTip.SetTip(autoPalette, "Use the palette of the C64U; it is read when you select Start");
        ToolTip.SetTip(readPalette, "Reads the current colors through the Command Interface (firmware 3.15 and later, " +
            "must be enabled on the C64U) and uses them right away. The C64 pauses for about a second.");
        void UpdatePaletteLabel()
        {
            paletteLabel.Text = "Palette: " + (readFromDevice ? "read from C64U"
                : palettePath == "" ? "automatic (from C64U)" : Path.GetFileName(palettePath));
            autoPalette.IsEnabled = palettePath != "";
        }
        loadPalette.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Load palette",
                FileTypeFilter =
                [
                    new FilePickerFileType("VICE palette") { Patterns = ["*.vpl", "*.VPL"] },
                    FilePickerFileTypes.All
                ]
            });
            if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path)
                return;

            try
            {
                palette = VicPalette.LoadVpl(path);
                palettePath = path;
                readFromDevice = false;
                paletteChanged = true;
                UpdatePaletteLabel();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                paletteLabel.Text = ex.Message;
            }
        };
        autoPalette.Click += (_, _) =>
        {
            palette = null;
            palettePath = "";
            readFromDevice = false;
            paletteChanged = true;
            UpdatePaletteLabel();
        };
        readPalette.Click += async (_, _) =>
        {
            readPalette.IsEnabled = false;
            paletteLabel.Text = "Reading palette from C64U...";
            try
            {
                viewModel.SetDevicePalette(await viewModel.ReadActivePaletteAsync());
                if (viewModel.PaletteFile != "")
                    viewModel.SetPaletteFile("", null); // a loaded file would hide these colors
                palette = null;
                palettePath = "";
                paletteChanged = false; // already in use, nothing left for Apply
                readFromDevice = true;
                UpdatePaletteLabel();
            }
            catch (Exception ex) when (ex is UltimateRestException or OperationCanceledException)
            {
                paletteLabel.Text = ex.Message;
            }
            finally
            {
                readPalette.IsEnabled = true;
            }
        };
        UpdatePaletteLabel();

        var apply = new Button { Content = "Apply", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        apply.Click += (_, _) =>
        {
            viewModel.SetCrtSettings(enabled.IsChecked == true, (int)strength.Value,
                glowEnabled.IsChecked == true, (int)glow.Value);
            if (paletteChanged)
                viewModel.SetPaletteFile(palettePath, palette);
            Close();
        };
        cancel.Click += (_, _) => Close();
        Content = new StackPanel
        {
            Margin = new Thickness(24), Spacing = 12,
            Children = { enabled, label, strength, new Separator(), glowEnabled, glowLabel, glow, new Separator(), paletteLabel, new StackPanel
            {
                Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8,
                Children = { loadPalette, autoPalette }
            }, readPalette, new Separator(), new StackPanel
            {
                Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8,
                Children = { apply, cancel }
            } }
        };
    }
}
