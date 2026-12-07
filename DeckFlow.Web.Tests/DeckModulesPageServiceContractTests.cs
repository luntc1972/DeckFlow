using DeckFlow.Web.Services.Modular;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class DeckModulesPageServiceContractTests
{
    [Fact]
    public void IDeckModulesPageService_EveryMethod_IsAbstract()
    {
        Assert.All(typeof(IDeckModulesPageService).GetMethods(), method =>
            Assert.True(method.IsAbstract, $"{method.Name} must not have a default interface implementation."));
    }

    [Fact]
    public void IDeckModulesPageService_EveryImplementer_DeclaresCompileAsync()
    {
        var interfaceType = typeof(IDeckModulesPageService);
        var testAssembly = typeof(DeckModulesPageServiceContractTests).Assembly;
        var implementers = typeof(DeckModulesPageService).Assembly.GetTypes()
            .Concat(testAssembly.GetTypes())
            .Where(type => interfaceType.IsAssignableFrom(type) && type.IsClass && !type.IsAbstract)
            .ToArray();

        Assert.Contains(typeof(DeckModulesPageService), implementers);
        Assert.Contains(implementers, type => type.Assembly == testAssembly);

        Assert.All(implementers, type =>
        {
            var map = type.GetInterfaceMap(interfaceType);
            var index = Array.FindIndex(map.InterfaceMethods, method => method.Name == nameof(IDeckModulesPageService.CompileAsync));
            Assert.True(index >= 0, $"{type.FullName} must map CompileAsync.");
            Assert.True(map.TargetMethods[index].DeclaringType == type, $"{type.FullName} must declare its own CompileAsync.");
        });
    }
}
