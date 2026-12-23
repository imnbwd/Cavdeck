using System.Threading;
using System.Windows;
using System.Windows.Markup;
using System.Xml.Linq;
using Cavdeck.App.Services;
using Xunit;
using WpfApplication = System.Windows.Application;

namespace Cavdeck.App.Tests;

// xUnit runs non-parallel collections after parallel ones. Only this collection
// creates an Application, so detached resource/STA tests never see its resources.
[CollectionDefinition(WpfApplicationCollection.Name, DisableParallelization = true)]
public sealed class WpfApplicationCollection : ICollectionFixture<WpfApplicationTestHost>
{
    public const string Name = "WPF application resources";
}

public sealed class WpfApplicationTestHost : IDisposable
{
    private readonly Thread _thread;
    private readonly TaskCompletionSource<WpfApplication> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public WpfApplicationTestHost()
    {
        _thread = new Thread(() =>
        {
            try
            {
                var app = new WpfApplication { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                LoadAppResources(app);
                _ready.SetResult(app);
                app.Run();
            }
            catch (Exception exception)
            {
                _ready.TrySetException(exception);
            }
        }) { IsBackground = true };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    private static void LoadAppResources(WpfApplication app)
    {
        // Register each dictionary on Application before loading its successors.
        // Unlike detached resource tests, real window/template BAML defers some
        // StaticResource lookups to the live application scope.
        XNamespace wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var xaml = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "CavdeckApp.xaml"));
        var dictionary = xaml.Root!.Element(wpf + "Application.Resources")!.Element(wpf + "ResourceDictionary")!;
        var baseUri = AppResourceUri.Absolute("App.xaml");
        foreach (var source in dictionary.Element(wpf + "ResourceDictionary.MergedDictionaries")!.Elements())
        {
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri(baseUri, source.Attribute("Source")!.Value)
            });
        }
        foreach (var element in dictionary.Elements(wpf + "Style"))
        {
            var style = (Style)XamlReader.Parse(element.ToString(), new ParserContext { BaseUri = baseUri });
            app.Resources.Add(style.TargetType, style);
        }
    }

    public void Run(string theme, Action<WpfApplication> action) =>
        RunAsync(theme, app => { action(app); return Task.CompletedTask; });

    public void RunAsync(string theme, Func<WpfApplication, Task> action)
    {
        var app = _ready.Task.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
        app.Dispatcher.InvokeAsync<Task>(async () =>
        {
            app.Resources.MergedDictionaries[0] = new ResourceDictionary
            {
                Source = AppResourceUri.Absolute($"Themes/Colors.{theme}.xaml")
            };
            await action(app);
        }).Task.Unwrap().WaitAsync(TimeSpan.FromSeconds(45)).GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        if (_ready.Task.IsCompletedSuccessfully)
            _ready.Task.Result.Dispatcher.InvokeAsync(() => _ready.Task.Result.Shutdown());
        Assert.True(_thread.Join(TimeSpan.FromSeconds(10)), "WPF application test host did not shut down.");
    }
}
