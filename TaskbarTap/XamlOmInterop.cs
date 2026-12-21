using System.Runtime.InteropServices;

namespace VisuaLumeTaskbarHost;

public enum VisualMutationType : int
{
    Add = 0,
    Remove = 1
}

public enum VisualElementState : int
{
    ErrorResolved = 0,
    ErrorResourceNotFound = 1,
    ErrorInvalidResource = 2
}

[StructLayout(LayoutKind.Sequential)]
public struct ParentChildRelation
{
    public ulong Parent;
    public ulong Child;
    public uint ChildIndex;
}

[StructLayout(LayoutKind.Sequential)]
public struct SourceInfo
{
    public IntPtr FileName;      // BSTR
    public uint LineNumber;
    public uint ColumnNumber;
    public uint CharPosition;
    public IntPtr Hash;          // BSTR
}

[StructLayout(LayoutKind.Sequential)]
public struct VisualElement
{
    public ulong Handle;
    public SourceInfo SrcInfo;
    public IntPtr Type;          // BSTR
    public IntPtr Name;          // BSTR
    public uint NumChildren;
}

[StructLayout(LayoutKind.Sequential)]
public struct PropertyChainSource
{
    public ulong Handle;
    public IntPtr TargetType;    // BSTR
    public IntPtr Name;          // BSTR
    public int Source;           // BaseValueSource
    public SourceInfo SrcInfo;
}

[StructLayout(LayoutKind.Sequential)]
public struct PropertyChainValue
{
    public uint Index;
    public IntPtr Type;          // BSTR
    public IntPtr DeclaringType; // BSTR
    public IntPtr ValueType;     // BSTR
    public IntPtr ItemType;      // BSTR
    public IntPtr Value;         // BSTR
    public int Overridden;       // BOOL
    public long MetadataBits;    // hyper
    public IntPtr PropertyName;  // BSTR
    public uint PropertyChainIndex;
}

[ComImport]
[Guid("FC4801A3-2BA9-11CF-A229-00AA003D7352")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IObjectWithSite
{
    [PreserveSig]
    int SetSite(IntPtr pUnkSite);

    [PreserveSig]
    int GetSite(ref Guid riid, out IntPtr ppvSite);
}

[ComImport]
[Guid("AA7A8931-80E4-4FEC-8F3B-553F87B4966E")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IVisualTreeServiceCallback
{
    [PreserveSig]
    int OnVisualTreeChange(
        ParentChildRelation relation,
        VisualElement element,
        VisualMutationType mutationType);
}

[ComImport]
[Guid("BAD9EB88-AE77-4397-B948-5FA2DB0A19EA")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IVisualTreeServiceCallback2
{
    [PreserveSig]
    int OnVisualTreeChange(
        ParentChildRelation relation,
        VisualElement element,
        VisualMutationType mutationType);

    [PreserveSig]
    int OnElementStateChanged(
        ulong element,
        VisualElementState elementState,
        [MarshalAs(UnmanagedType.LPWStr)] string? context);
}

[ComImport]
[Guid("A593B11A-D17F-48BB-8F66-83910731C8A5")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IVisualTreeService
{
    [PreserveSig]
    int AdviseVisualTreeChange(IVisualTreeServiceCallback pCallback);

    [PreserveSig]
    int UnadviseVisualTreeChange(IVisualTreeServiceCallback pCallback);

    [PreserveSig]
    int GetEnums(out uint pCount, out IntPtr ppEnums);

    [PreserveSig]
    int CreateInstance(
        [MarshalAs(UnmanagedType.BStr)] string typeName,
        [MarshalAs(UnmanagedType.BStr)] string? value,
        out ulong pInstanceHandle);

    [PreserveSig]
    int GetPropertyValuesChain(
        ulong instanceHandle,
        out uint pSourceCount,
        out IntPtr ppPropertySources,
        out uint pPropertyCount,
        out IntPtr ppPropertyValues);

    [PreserveSig]
    int SetProperty(
        ulong instanceHandle,
        ulong value,
        uint propertyIndex);

    [PreserveSig]
    int ClearProperty(
        ulong instanceHandle,
        uint propertyIndex);

    [PreserveSig]
    int GetCollectionCount(ulong instanceHandle, out uint pCollectionSize);

    [PreserveSig]
    int GetCollectionElements(
        ulong instanceHandle,
        uint startIndex,
        ref uint pElementCount,
        out IntPtr ppElementValues);

    [PreserveSig]
    int AddChild(ulong parent, ulong child, uint index);

    [PreserveSig]
    int RemoveChild(ulong parent, uint index);

    [PreserveSig]
    int ClearChildren(ulong parent);
}

[ComImport]
[Guid("130F5136-EC43-4F61-89C7-9801A36D2E95")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IVisualTreeService2
{
    [PreserveSig]
    int AdviseVisualTreeChange(IVisualTreeServiceCallback pCallback);

    [PreserveSig]
    int UnadviseVisualTreeChange(IVisualTreeServiceCallback pCallback);

    [PreserveSig]
    int GetEnums(out uint pCount, out IntPtr ppEnums);

    [PreserveSig]
    int CreateInstance(
        [MarshalAs(UnmanagedType.BStr)] string typeName,
        [MarshalAs(UnmanagedType.BStr)] string? value,
        out ulong pInstanceHandle);

    [PreserveSig]
    int GetPropertyValuesChain(
        ulong instanceHandle,
        out uint pSourceCount,
        out IntPtr ppPropertySources,
        out uint pPropertyCount,
        out IntPtr ppPropertyValues);

    [PreserveSig]
    int SetProperty(
        ulong instanceHandle,
        ulong value,
        uint propertyIndex);

    [PreserveSig]
    int ClearProperty(
        ulong instanceHandle,
        uint propertyIndex);

    [PreserveSig]
    int GetCollectionCount(ulong instanceHandle, out uint pCollectionSize);

    [PreserveSig]
    int GetCollectionElements(
        ulong instanceHandle,
        uint startIndex,
        ref uint pElementCount,
        out IntPtr ppElementValues);

    [PreserveSig]
    int AddChild(ulong parent, ulong child, uint index);

    [PreserveSig]
    int RemoveChild(ulong parent, uint index);

    [PreserveSig]
    int ClearChildren(ulong parent);

    // IVisualTreeService2
    [PreserveSig]
    int GetPropertyIndex(
        ulong obj,
        [MarshalAs(UnmanagedType.LPWStr)] string propertyName,
        out uint pPropertyIndex);

    [PreserveSig]
    int GetProperty(
        ulong obj,
        uint propertyIndex,
        out ulong pValue);

    [PreserveSig]
    int ReplaceResource(
        ulong resourceDictionary,
        ulong key,
        ulong newValue);

    [PreserveSig]
    int RenderTargetBitmap(
        ulong handle,
        int options,
        uint maxPixelWidth,
        uint maxPixelHeight,
        out IntPtr ppBitmapData);
}

internal static class XamlOmGuids
{
    public static readonly Guid IID_IVisualTreeService = new("A593B11A-D17F-48BB-8F66-83910731C8A5");
    public static readonly Guid IID_IVisualTreeService2 = new("130F5136-EC43-4F61-89C7-9801A36D2E95");
}
