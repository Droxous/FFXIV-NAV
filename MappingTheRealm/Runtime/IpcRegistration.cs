using Dalamud.Plugin.Ipc;
using MappingTheRealm.Runtime;
using System;

namespace MappingTheRealm;

internal static class IpcRegistration
{
    internal static SharedEndpoints Shared { get; } = new();

    private static void Publish(this ShutdownPlan lifetime, Action register, Action unregister)
    {
        if (lifetime.SharesEndpoints)
        {
            lifetime.Append(Shared.Add(register, unregister));
            return;
        }
        register();
        lifetime.Append(unregister);
    }

    internal static void PublishFunc<TResult>(this ShutdownPlan lifetime,
        ICallGateProvider<TResult> gate, Func<TResult> handler)
    {
        lifetime.Publish(() => gate.RegisterFunc(handler), gate.UnregisterFunc);
    }

    internal static void PublishFunc<T1, TResult>(this ShutdownPlan lifetime,
        ICallGateProvider<T1, TResult> gate, Func<T1, TResult> handler)
    {
        lifetime.Publish(() => gate.RegisterFunc(handler), gate.UnregisterFunc);
    }

    internal static void PublishFunc<T1, T2, TResult>(this ShutdownPlan lifetime,
        ICallGateProvider<T1, T2, TResult> gate, Func<T1, T2, TResult> handler)
    {
        lifetime.Publish(() => gate.RegisterFunc(handler), gate.UnregisterFunc);
    }

    internal static void PublishFunc<T1, T2, T3, TResult>(this ShutdownPlan lifetime,
        ICallGateProvider<T1, T2, T3, TResult> gate, Func<T1, T2, T3, TResult> handler)
    {
        lifetime.Publish(() => gate.RegisterFunc(handler), gate.UnregisterFunc);
    }

    internal static void PublishFunc<T1, T2, T3, T4, TResult>(this ShutdownPlan lifetime,
        ICallGateProvider<T1, T2, T3, T4, TResult> gate, Func<T1, T2, T3, T4, TResult> handler)
    {
        lifetime.Publish(() => gate.RegisterFunc(handler), gate.UnregisterFunc);
    }

    internal static void PublishFunc<T1, T2, T3, T4, T5, TResult>(this ShutdownPlan lifetime,
        ICallGateProvider<T1, T2, T3, T4, T5, TResult> gate, Func<T1, T2, T3, T4, T5, TResult> handler)
    {
        lifetime.Publish(() => gate.RegisterFunc(handler), gate.UnregisterFunc);
    }

    internal static void PublishAction(this ShutdownPlan lifetime,
        ICallGateProvider<object> gate, Action handler)
    {
        lifetime.Publish(() => gate.RegisterAction(handler), gate.UnregisterAction);
    }
}
