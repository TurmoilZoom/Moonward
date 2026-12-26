using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Starward.Features.LanTransfer;

/// <summary>
/// Windows 防火墙与网络类别的 COM 接口。接口里方法的顺序取自 Windows SDK 10.0.26100 头文件，用不到的只占位，不能调用。
/// </summary>
/// <remarks>
/// 一次要读几百条规则，用完立即释放，不等垃圾回收。
/// </remarks>
internal static unsafe partial class FirewallInterop
{

    public const int NET_FW_PROFILE2_DOMAIN = 1;
    public const int NET_FW_PROFILE2_PRIVATE = 2;
    public const int NET_FW_PROFILE2_PUBLIC = 4;
    public const int NET_FW_PROFILE2_ALL = 0x7FFFFFFF;

    public const int NET_FW_RULE_DIR_IN = 1;

    public const int NET_FW_ACTION_BLOCK = 0;
    public const int NET_FW_ACTION_ALLOW = 1;

    public const int NET_FW_IP_PROTOCOL_TCP = 6;
    public const int NET_FW_IP_PROTOCOL_UDP = 17;
    public const int NET_FW_IP_PROTOCOL_ANY = 256;

    public const int NLM_NETWORK_CATEGORY_PRIVATE = 1;
    public const int NLM_NETWORK_CATEGORY_DOMAIN_AUTHENTICATED = 2;

    private const uint CLSCTX_ALL = 23;

    private static readonly Guid CLSID_NetFwPolicy2 = new("E2B3C97F-6AE1-41AC-817A-F6F92166D7DD");
    private static readonly Guid CLSID_NetFwRule = new("2C5BC43E-3369-4C33-AB0C-BE9469677AF4");
    private static readonly Guid CLSID_NetworkListManager = new("DCB00C01-570F-4A9B-8D69-199FDBA5723B");
    private static readonly Guid IID_IUnknown = new("00000000-0000-0000-C000-000000000046");


    public static INetFwPolicy2 CreatePolicy() => (INetFwPolicy2)CreateInstance(CLSID_NetFwPolicy2);

    /// <summary>新建一条还没有加入防火墙的规则。</summary>
    public static INetFwRule CreateRule() => (INetFwRule)CreateInstance(CLSID_NetFwRule);

    public static INetworkListManager CreateNetworkListManager() => (INetworkListManager)CreateInstance(CLSID_NetworkListManager);


    /// <summary>
    /// 逐条取出规则，由调用方用 <see cref="Release"/> 释放。
    /// </summary>
    public static IEnumerable<INetFwRule> Enumerate(INetFwRules rules)
    {
        object unknown = Wrap(rules.GetNewEnum());
        try
        {
            var enumerator = (IEnumVariant)unknown;
            while (GetNext(enumerator) is INetFwRule rule)
            {
                yield return rule;
            }
        }
        finally
        {
            Release(unknown);
        }
    }


    public static void Release(object? value) => (value as ComObject)?.FinalRelease();


    private static INetFwRule? GetNext(IEnumVariant enumerator)
    {
        ComVariant value = default;
        uint fetched = 0;
        int hr = enumerator.Next(1, &value, &fetched);
        Marshal.ThrowExceptionForHR(hr);
        if (fetched == 0)
        {
            return null;
        }
        try
        {
            return (INetFwRule)UniqueComInterfaceMarshaller<object>.ConvertToManaged((void*)value.GetRawDataRef<nint>())!;
        }
        finally
        {
            value.Dispose();
        }
    }


    private static object CreateInstance(Guid clsid)
    {
        Marshal.ThrowExceptionForHR(CoCreateInstance(in clsid, 0, CLSCTX_ALL, in IID_IUnknown, out nint result));
        return Wrap(result);
    }


    /// <summary>
    /// 包装成托管对象，并接管传入的引用。
    /// </summary>
    private static object Wrap(nint unknown)
    {
        try
        {
            return UniqueComInterfaceMarshaller<object>.ConvertToManaged((void*)unknown)!;
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }


    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint result);

}


/// <summary>自动化接口开头的 4 个方法，都用不到，只占位。</summary>
[GeneratedComInterface(StringMarshalling = StringMarshalling.Custom, StringMarshallingCustomType = typeof(BStrStringMarshaller)), Guid("00020400-0000-0000-C000-000000000046")]
internal partial interface IDispatchSlots
{
    void GetTypeInfoCount();
    void GetTypeInfo();
    void GetIDsOfNames();
    void Invoke();
}


[GeneratedComInterface, Guid("00020404-0000-0000-C000-000000000046")]
internal unsafe partial interface IEnumVariant
{
    [PreserveSig]
    int Next(uint count, ComVariant* values, uint* fetched);
}


[GeneratedComInterface(StringMarshalling = StringMarshalling.Custom, StringMarshallingCustomType = typeof(BStrStringMarshaller)), Guid("98325047-C671-4174-8D81-DEFCD3F03186")]
internal partial interface INetFwPolicy2 : IDispatchSlots
{
    void GetCurrentProfileTypes();
    [return: MarshalAs(UnmanagedType.VariantBool)]
    bool GetFirewallEnabled(int profile);
    void PutFirewallEnabled();
    void GetExcludedInterfaces();
    void PutExcludedInterfaces();
    [return: MarshalAs(UnmanagedType.VariantBool)]
    bool GetBlockAllInboundTraffic(int profile);
    void PutBlockAllInboundTraffic();
    void GetNotificationsDisabled();
    void PutNotificationsDisabled();
    void GetUnicastResponsesToMulticastBroadcastDisabled();
    void PutUnicastResponsesToMulticastBroadcastDisabled();
    [return: MarshalUsing(typeof(UniqueComInterfaceMarshaller<INetFwRules>))]
    INetFwRules GetRules();
    void GetServiceRestriction();
    void EnableRuleGroup();
    void IsRuleGroupEnabled();
    void RestoreLocalFirewallDefaults();
    int GetDefaultInboundAction(int profile);
}


[GeneratedComInterface(StringMarshalling = StringMarshalling.Custom, StringMarshallingCustomType = typeof(BStrStringMarshaller)), Guid("9C4C6277-5027-441E-AFAE-CA1F542DA009")]
internal partial interface INetFwRules : IDispatchSlots
{
    int GetCount();
    void Add(INetFwRule rule);
    void Remove();
    void Item();
    nint GetNewEnum();
}


[GeneratedComInterface(StringMarshalling = StringMarshalling.Custom, StringMarshallingCustomType = typeof(BStrStringMarshaller)), Guid("AF230D27-BABA-4E42-ACED-F524F22CFCE2")]
internal partial interface INetFwRule : IDispatchSlots
{
    string? GetName();
    void PutName(string? value);
    void GetDescription();
    void PutDescription();
    string? GetApplicationName();
    void PutApplicationName(string? value);
    string? GetServiceName();
    void PutServiceName();
    int GetProtocol();
    void PutProtocol(int value);
    string? GetLocalPorts();
    void PutLocalPorts(string? value);
    void GetRemotePorts();
    void PutRemotePorts();
    void GetLocalAddresses();
    void PutLocalAddresses();
    string? GetRemoteAddresses();
    void PutRemoteAddresses(string? value);
    void GetIcmpTypesAndCodes();
    void PutIcmpTypesAndCodes();
    int GetDirection();
    void PutDirection(int value);
    void GetInterfaces();
    void PutInterfaces();
    void GetInterfaceTypes();
    void PutInterfaceTypes();
    [return: MarshalAs(UnmanagedType.VariantBool)]
    bool GetEnabled();
    void PutEnabled([MarshalAs(UnmanagedType.VariantBool)] bool value);
    void GetGrouping();
    void PutGrouping();
    /// <param name="value">传入 0：系统只往里面叠加标志位，不会先清零。</param>
    void GetProfiles(ref int value);
    void PutProfiles(int value);
    void GetEdgeTraversal();
    void PutEdgeTraversal();
    int GetAction();
    void PutAction(int value);
}


[GeneratedComInterface(StringMarshalling = StringMarshalling.Custom, StringMarshallingCustomType = typeof(BStrStringMarshaller)), Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B")]
internal partial interface INetworkListManager : IDispatchSlots
{
    void GetNetworks();
    void GetNetwork();
    [return: MarshalUsing(typeof(UniqueComInterfaceMarshaller<IEnumNetworkConnections>))]
    IEnumNetworkConnections GetNetworkConnections();
}


[GeneratedComInterface(StringMarshalling = StringMarshalling.Custom, StringMarshallingCustomType = typeof(BStrStringMarshaller)), Guid("DCB00006-570F-4A9B-8D69-199FDBA5723B")]
internal partial interface IEnumNetworkConnections : IDispatchSlots
{
    void GetNewEnum();
    [PreserveSig]
    int Next(uint count, [MarshalUsing(typeof(UniqueComInterfaceMarshaller<INetworkConnection>))] out INetworkConnection? connection, out uint fetched);
}


[GeneratedComInterface(StringMarshalling = StringMarshalling.Custom, StringMarshallingCustomType = typeof(BStrStringMarshaller)), Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B")]
internal partial interface INetworkConnection : IDispatchSlots
{
    [return: MarshalUsing(typeof(UniqueComInterfaceMarshaller<INetwork>))]
    INetwork GetNetwork();
    void GetIsConnectedToInternet();
    void GetIsConnected();
    void GetConnectivity();
    void GetConnectionId();
    Guid GetAdapterId();
}


[GeneratedComInterface(StringMarshalling = StringMarshalling.Custom, StringMarshallingCustomType = typeof(BStrStringMarshaller)), Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B")]
internal partial interface INetwork : IDispatchSlots
{
    void GetName();
    void SetName();
    void GetDescription();
    void SetDescription();
    void GetNetworkId();
    void GetDomainType();
    void GetNetworkConnections();
    void GetTimeCreatedAndConnected();
    void GetIsConnectedToInternet();
    void GetIsConnected();
    void GetConnectivity();
    int GetCategory();
}
