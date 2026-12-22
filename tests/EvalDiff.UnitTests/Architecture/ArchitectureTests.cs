using System.Reflection;
using EvalDiff.Api.Controllers;
using EvalDiff.Application.Datasets;
using EvalDiff.Domain.Common;
using EvalDiff.Infrastructure.Persistence;

namespace EvalDiff.UnitTests.Architecture;

/// <summary>
/// Enforces Clean Architecture dependency boundaries and Domain encapsulation rules automatically in CI.
/// </summary>
public sealed class ArchitectureTests
{
    private static readonly Assembly DomainAssembly = typeof(BaseEntity).Assembly;
    private static readonly Assembly ApplicationAssembly = typeof(IDatasetService).Assembly;
    private static readonly Assembly InfrastructureAssembly = typeof(AppDbContext).Assembly;
    private static readonly Assembly ApiAssembly = typeof(ApiControllerBase).Assembly;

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
    public void ApiControllers_ShouldInheritFrom_ApiControllerBase()
    {
        var controllerTypes = ApiAssembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && t.Name.EndsWith("Controller", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(controllerTypes);

        foreach (var controller in controllerTypes)
        {
            Assert.True(
                controller.IsSubclassOf(typeof(ApiControllerBase)),
                $"Controller '{controller.Name}' must inherit from ApiControllerBase.");
        }
    }
}
