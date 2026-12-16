using MawidFlow.Application;
using MawidFlow.Domain;
using MawidFlow.Infrastructure;
using Xunit;

namespace MawidFlow.UnitTests.Architecture;

public sealed class LayerBoundaryTests
{
    [Fact]
    public void Domain_MustNotReference_AnyProjectOrFrameworkInfrastructure()
    {
        var refs = typeof(DomainAssemblyMarker).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToArray();
        Assert.DoesNotContain(refs, r => r.StartsWith("MawidFlow.", StringComparison.Ordinal));
        Assert.DoesNotContain(refs, r => r.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));
        Assert.DoesNotContain(refs, r => r.StartsWith("Npgsql", StringComparison.Ordinal));
        Assert.DoesNotContain(refs, r => r.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
        Assert.DoesNotContain(refs, r => r.Contains("Identity", StringComparison.Ordinal));
        Assert.DoesNotContain(refs, r => r.StartsWith("MediatR", StringComparison.Ordinal));
    }

    [Fact]
    public void Application_MustOnlyReference_Domain_AndNoEfCoreOrNpgsqlOrAspNetCore()
    {
        var refs = typeof(ApplicationAssemblyMarker).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToArray();
        Assert.DoesNotContain(refs, r => r is "MawidFlow.Infrastructure" or "MawidFlow.Api");
        Assert.DoesNotContain(refs, r => r.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));
        Assert.DoesNotContain(refs, r => r.StartsWith("Npgsql", StringComparison.Ordinal));
        Assert.DoesNotContain(refs, r => r.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
        Assert.DoesNotContain(refs, r => r.StartsWith("MediatR", StringComparison.Ordinal));
    }

    [Fact]
    public void Infrastructure_MustNotReference_Api()
    {
        var refs = typeof(InfrastructureAssemblyMarker).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToArray();
        Assert.DoesNotContain(refs, r => r == "MawidFlow.Api");
    }
}
