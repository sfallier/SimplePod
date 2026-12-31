using System.Reflection;

namespace SimplePod.Core.Tests;

public class SmokeTests
{
    [Fact]
    public void CoreAssemblyLoads()
    {
        var assembly = Assembly.Load("SimplePod.Core");

        Assert.Equal("SimplePod.Core", assembly.GetName().Name);
    }
}
