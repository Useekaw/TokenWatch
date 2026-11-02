using System.Reflection;

namespace TokenWatch.Core.Tests;

public class CoreAssemblyTests
{
    [Fact]
    public void Core_references_no_wpf_assemblies()
    {
        var references = Assembly.Load("TokenWatch.Core")
            .GetReferencedAssemblies()
            .Select(reference => reference.Name);

        Assert.DoesNotContain(references, name =>
            name is "WindowsBase" or "PresentationCore" or "PresentationFramework");
    }
}
