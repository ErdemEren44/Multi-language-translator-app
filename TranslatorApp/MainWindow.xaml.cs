using System;
using System.Collections.Generic;
using System.Windows;

namespace TranslatorApp;

public partial class MainWindow : Window
{
    private readonly TranslatorService _translator;
    private readonly List<string> _languages = new List<string> { "en","tr","de","fr","es","it","ru","ar","zh-Hans","ja","ko" };

    public MainWindow()
    {
        InitializeComponent();
        SourceLangBox.ItemsSource = _languages;
        TargetLangBox.ItemsSource = _languages;
        SourceLangBox.SelectedItem = "en";
        TargetLangBox.SelectedItem = "tr";
        var key = Environment.GetEnvironmentVariable("AZURE_TRANSLATOR_KEY");
        var region = Environment.GetEnvironmentVariable("AZURE_TRANSLATOR_REGION");
        _translator = new TranslatorService(key, region);
    }

    private async void TranslateButton_Click(object sender, RoutedEventArgs e)
    {
        TranslateButton.IsEnabled = false;
        var hasAzure = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AZURE_TRANSLATOR_KEY"))
                        && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AZURE_TRANSLATOR_REGION"));
        StatusText.Text = hasAzure ? "Azure ile çeviriliyor..." : "LibreTranslate ile çeviriliyor...";
        var text = InputTextBox.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            StatusText.Text = "Metin girin";
            TranslateButton.IsEnabled = true;
            return;
        }
        var from = SourceLangBox.SelectedItem as string;
        var to = TargetLangBox.SelectedItem as string;
        try
        {
            var result = await _translator.TranslateAsync(text, from, to);
            OutputTextBox.Text = result;
            StatusText.Text = "Tamam";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
        finally
        {
            TranslateButton.IsEnabled = true;
        }
    }
}
