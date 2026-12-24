using Xunit;

// WPF WindowChrome and property descriptors share process-wide mutable caches.
// Keep independent STA test hosts from changing these caches concurrently.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
