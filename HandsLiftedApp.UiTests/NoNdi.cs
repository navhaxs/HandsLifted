using System.Runtime.CompilerServices;
using AvaloniaNDI;

namespace HandsLiftedApp.UiTests;

/// <summary>Keeps real NDI senders out of the testhost: see <see cref="NdiSender.DisableVariable"/>.</summary>
internal static class NoNdi
{
    [ModuleInitializer]
    internal static void Disable() => Environment.SetEnvironmentVariable(NdiSender.DisableVariable, "1");
}
