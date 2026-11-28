using BenchmarkDotNet.Running;

// dotnet run -c Release --project benchmarks/ExpensesBot.Benchmarks -- --filter '*'
BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
