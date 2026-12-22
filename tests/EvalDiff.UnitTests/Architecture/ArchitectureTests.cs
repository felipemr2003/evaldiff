using System.Reflection;
using EvalDiff.Api.Endpoints;
using EvalDiff.Application.Datasets;
using EvalDiff.Domain.Common;
using EvalDiff.Infrastructure.Persistence;

namespace EvalDiff.UnitTests.Architecture;

/// <summary>
/// Enforces Clean Architecture dependency boundaries, Domain encapsulation, and Minimal API module governance in CI.
/// </summary>
public sealed class ArchitectureTests
{
    private static readonly Assembly DomainAssembly = typeof(BaseEntity).Assembly;
    private static readonly Assembly ApplicationAssembly = typeof(IDatasetService).Assembly;
    private static readonly Assembly InfrastructureAssembly = typeof(AppDbContext).Assembly;
    private static readonly Assembly ApiAssembly = typeof(IEndpointModule).Assembly;

    [Fact]
    public void Domain_ShouldNotDependOn_Application_Infrastructure_Or_Api()
    {
        var referencedNames = DomainAssembly.GetReferencedAssemblies().Select(a => a.Name).ToHashSet();

        Assert.DoesNotContain(ApplicationAssembly.GetName().Name, referencedNames);
        Assert.DoesNotContain(InfrastructureAssembly.GetName().Name, referencedNames);
        Assert.DoesNotContain(ApiAssembly.GetName().Name, referencedNames);
    }

    [Fact]
    public void Application_ShouldNotDependOn_Infrastructure_Or_Api()
    {
        var referencedNames = ApplicationAssembly.GetReferencedAssemblies().Select(a => a.Name).ToHashSet();

        Assert.DoesNotContain(InfrastructureAssembly.GetName().Name, referencedNames);
        Assert.DoesNotContain(ApiAssembly.GetName().Name, referencedNames);
    }

    [Fact]
    public void DomainEntities_ShouldBeSealed_AndAvoidPublicParameterlessConstructors()
    {
        var entityTypes = DomainAssembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && t.IsSubclassOf(typeof(BaseEntity)))
            .ToList();

        Assert.NotEmpty(entityTypes);

        foreach (var entityType in entityTypes)
        {
            Assert.True(entityType.IsSealed, $"Entity '{entityType.Name}' should be sealed.");
            var publicParameterlessCtor = entityType.GetConstructor(Type.EmptyTypes);
            Assert.Null(publicParameterlessCtor);
        }
    }

    [Fact]
    public void ApiEndpoints_ShouldBeSealed_AndImplement_IEndpointModule()
    {
        var endpointTypes = ApiAssembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && t.Name.EndsWith("Endpoints", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(endpointTypes);

        foreach (var endpoint in endpointTypes)
        {
            Assert.True(endpoint.IsSealed, $"Endpoint module '{endpoint.Name}' should be sealed.");
            Assert.True(
                typeof(IEndpointModule).IsAssignableFrom(endpoint),
                $"Endpoint module '{endpoint.Name}' must implement IEndpointModule.");
        }
    }
}
