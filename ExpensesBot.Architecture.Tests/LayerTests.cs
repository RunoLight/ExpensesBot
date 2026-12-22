using System.Reflection;
using FluentAssertions;
using NetArchTest.Rules;

namespace ExpensesBot.Architecture.Tests;

/// <summary>
/// The rules the code is organised by, checked against the compiled assemblies, so a shortcut
/// that breaks one fails the build instead of waiting for a reviewer to notice.
/// </summary>
public class LayerTests
{
    private static readonly Assembly Api = typeof(ExpensesBot.Api.Application.TransactionService).Assembly;
    private static readonly Assembly Data = typeof(ExpensesBot.Data.ExpensesDbContext).Assembly;
    private static readonly Assembly Worker = typeof(ExpensesBot.Worker.Bot.TelegramBotHandler).Assembly;
    private static readonly Assembly Client = typeof(ExpensesBot.UI.Services.ExpensesApiClient).Assembly;

    private static void ShouldPass(TestResult result, string because) =>
        result.IsSuccessful.Should().BeTrue($"{because}; offenders: {string.Join(", ", result.FailingTypeNames ?? [])}");

    [Fact]
    public void TheDataLayer_KnowsNothingOfTheHostsAboveIt() =>
        ShouldPass(Types.InAssembly(Data).ShouldNot()
            .HaveDependencyOnAny("ExpensesBot.Api", "ExpensesBot.Worker", "ExpensesBot.Client", "ExpensesBot.UI", "Microsoft.AspNetCore")
            .GetResult(), "the API and the Worker share Data, so it can't lean on either or on HTTP");

    [Fact]
    public void TheWorker_DoesNotReachIntoTheApi() =>
        ShouldPass(Types.InAssembly(Worker).ShouldNot().HaveDependencyOn("ExpensesBot.Api").GetResult(),
            "rules both need live in Data; the processes only share the database");

    [Fact]
    public void TheClient_TalksToTheApiOnlyOverHttp() =>
        ShouldPass(Types.InAssembly(Client).ShouldNot()
            .HaveDependencyOnAny("ExpensesBot.Api", "ExpensesBot.Data", "Microsoft.EntityFrameworkCore")
            .GetResult(), "the Mini App has its own DTOs; it must not compile against the server");

    [Fact]
    public void Endpoints_AndMcpTools_DoNotQueryTheDatabase() =>
        ShouldPass(Types.InAssembly(Api).That().ResideInNamespaceMatching(@"ExpensesBot\.Api\.(Endpoints|Mcp)")
            .ShouldNot().HaveDependencyOn("Microsoft.EntityFrameworkCore")
            .GetResult(), "endpoints translate HTTP to a service call; queries belong to services");

    [Fact]
    public void ApplicationServices_AreFreeOfHttp() =>
        ShouldPass(Types.InAssembly(Api).That().ResideInNamespace("ExpensesBot.Api.Application")
            .ShouldNot().HaveDependencyOnAny("Microsoft.AspNetCore.Http", "Microsoft.AspNetCore.Mvc")
            .GetResult(), "services return Result<T> and are tested without HTTP; status codes are the endpoints' business");

    [Fact]
    public void ApplicationServices_AreSealed() =>
        ShouldPass(Types.InAssembly(Api).That().ResideInNamespace("ExpensesBot.Api.Application").And().HaveNameEndingWith("Service")
            .Should().BeSealed().GetResult(), "nothing derives from them; sealed says so and lets the JIT devirtualise");

    [Fact]
    public void Contracts_DoNotExposeEntities() =>
        ShouldPass(Types.InAssembly(Api).That().ResideInNamespaceStartingWith("ExpensesBot.Api.Contracts")
            .ShouldNot().HaveDependencyOn("ExpensesBot.Data.Entities")
            .GetResult(), "the API's JSON is its own: changing a table must not change a response by accident");

    [Fact]
    public void Contracts_AreImmutable()
    {
        // NetArchTest's BeImmutable counts init-only setters as mutable, so this one is by reflection:
        // a property may be set only while the object is created (init), never afterwards.
        var mutable = Types.InAssembly(Api).That().ResideInNamespaceStartingWith("ExpensesBot.Api.Contracts").And().AreClasses()
            .GetTypes()
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.SetMethod is { IsPublic: true } setter &&
                            !setter.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(System.Runtime.CompilerServices.IsExternalInit)))
                .Select(p => $"{t.Name}.{p.Name}"))
            .ToList();

        mutable.Should().BeEmpty("requests and responses are values");
    }

    [Fact]
    public void Entities_ArePlainClasses_WithoutEfCore() =>
        ShouldPass(Types.InAssembly(Data).That().ResideInNamespace("ExpensesBot.Data.Entities")
            .ShouldNot().HaveDependencyOn("Microsoft.EntityFrameworkCore")
            .GetResult(), "the mapping lives in ExpensesDbContext, not in attributes on the entities");
}
