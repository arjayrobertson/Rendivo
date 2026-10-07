using System.Reflection;
using NetArchTest.Rules;

namespace Rendivo.ArchitectureTests;

/// <summary>Dependency rule: Domain ← Application ← Infrastructure / Api. Domain references nothing.</summary>
public class LayerDependencyTests
{
    private static readonly Assembly Domain = typeof(Domain.AssemblyReference).Assembly;
    private static readonly Assembly Application = typeof(Application.AssemblyReference).Assembly;
    private static readonly Assembly Infrastructure = typeof(Infrastructure.AssemblyReference).Assembly;

    private const string ApplicationNamespace = "Rendivo.Application";
    private const string InfrastructureNamespace = "Rendivo.Infrastructure";
    private const string ApiNamespace = "Rendivo.Api";

    [Fact]
    public void Domain_does_not_depend_on_other_layers()
    {
        var result = Types.InAssembly(Domain)
            .ShouldNot()
            .HaveDependencyOnAny(ApplicationNamespace, InfrastructureNamespace, ApiNamespace)
            .GetResult();

        result.FailingTypeNames.ShouldBeNull();
    }

    [Fact]
    public void Domain_does_not_reference_other_assemblies()
    {
        var references = Domain.GetReferencedAssemblies()
            .Select(reference => reference.Name)
            .Where(name => name is not null && name.StartsWith("Rendivo", StringComparison.Ordinal));

        references.ShouldBeEmpty();
    }

    [Fact]
    public void Application_does_not_depend_on_infrastructure_or_api()
    {
        var result = Types.InAssembly(Application)
            .ShouldNot()
            .HaveDependencyOnAny(InfrastructureNamespace, ApiNamespace)
            .GetResult();

        result.FailingTypeNames.ShouldBeNull();
    }

    /// <summary>
    /// Use cases reach the database only through repositories, so only Infrastructure can turn off the tenant
    /// query filter, and it does so in one named place (TEN-003, TEN-005).
    /// </summary>
    [Fact]
    [Trait("Rule", "TEN-003")]
    public void Application_does_not_use_entity_framework()
    {
        var result = Types.InAssembly(Application)
            .ShouldNot()
            .HaveDependencyOn("Microsoft.EntityFrameworkCore")
            .GetResult();

        result.FailingTypeNames.ShouldBeNull();
        Application.GetReferencedAssemblies()
            .Select(reference => reference.Name)
            .ShouldNotContain(name => name != null && name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));
    }

    [Fact]
    public void Domain_uses_only_the_base_class_library()
    {
        var references = Domain.GetReferencedAssemblies()
            .Select(reference => reference.Name!)
            .Where(name => !name.StartsWith("System", StringComparison.Ordinal) && name != "netstandard");

        references.ShouldBeEmpty();
    }

    [Fact]
    public void Infrastructure_does_not_depend_on_api()
    {
        var result = Types.InAssembly(Infrastructure)
            .ShouldNot()
            .HaveDependencyOn(ApiNamespace)
            .GetResult();

        result.FailingTypeNames.ShouldBeNull();
    }
}
