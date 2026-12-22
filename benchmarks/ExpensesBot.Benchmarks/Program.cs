using BenchmarkDotNet.Running;
using ExpensesBot.Benchmarks;

// dotnet run -c Release --project benchmarks/ExpensesBot.Benchmarks -- --filter '*'
BenchmarkSwitcher.FromAssembly(typeof(ParsingBenchmarks).Assembly).Run(args);
