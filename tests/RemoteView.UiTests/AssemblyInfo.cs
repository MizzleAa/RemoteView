using Xunit.Sdk;
using Xunit.v3;

// UI tests share one desktop: run them one at a time.
[assembly: Parallelization(Mode = ParallelMode.None)]
