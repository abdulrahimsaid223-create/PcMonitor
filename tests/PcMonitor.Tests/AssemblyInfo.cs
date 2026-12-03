using Xunit;

// Format.Units is a process-wide display preference, so tests must not race.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
