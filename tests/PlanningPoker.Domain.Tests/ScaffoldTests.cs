namespace PlanningPoker.Domain.Tests;

public class ScaffoldTests
{
    [Fact]
    public void Domain_assembly_is_referenced()
    {
        Assert.Equal("PlanningPoker.Domain", typeof(PlanningPoker.Domain.AssemblyMarker).Assembly.GetName().Name);
    }

    [Fact]
    public void Infrastructure_assembly_is_referenced()
    {
        Assert.Equal("PlanningPoker.Infrastructure", typeof(PlanningPoker.Infrastructure.AssemblyMarker).Assembly.GetName().Name);
    }
}
