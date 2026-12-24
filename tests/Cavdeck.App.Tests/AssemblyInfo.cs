using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

// WPF WindowChrome and property descriptors share process-wide mutable caches.
// Keep independent STA test hosts from changing these caches concurrently.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
[assembly: TestCollectionOrderer("Cavdeck.App.Tests.WpfTestCollectionOrderer", "Cavdeck.App.Tests")]

namespace Cavdeck.App.Tests;

// A WPF Application can only be created once per AppDomain. After shutdown,
// detached Window tests can no longer realize their default templates.
public sealed class WpfTestCollectionOrderer : ITestCollectionOrderer
{
    public IEnumerable<ITestCollection> OrderTestCollections(IEnumerable<ITestCollection> testCollections) =>
        testCollections.OrderBy(collection =>
            collection.DisplayName == WpfApplicationCollection.Name ||
            collection.CollectionDefinition?.Name == typeof(WpfApplicationCollection).FullName ? 1 : 0);
}
