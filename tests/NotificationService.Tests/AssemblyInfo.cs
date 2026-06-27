// The integration test spins up an in-process web host. Running it concurrently
// with the other test collections starves the host's startup and makes the first
// request flaky. This suite is tiny, so serialize collections for deterministic runs.
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]
