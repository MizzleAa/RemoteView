<#
.SYNOPSIS
  RDP ActiveX(mstscax.dll) 타입 라이브러리 도구.

.DESCRIPTION
  -Mode Dump    : 설치된 mstscax.dll의 인터페이스/속성/메서드/DISPID/이벤트/열거형을
                  docs/rdp/mstscax-api.md 로 덤프한다. RDP 속성명을 추측하지 않기 위한 "근거 자료".
  -Mode Interop : lib/interop/MSTSCLib.dll 인터롭 어셈블리를 생성한다 (M0에서 사용, 생성물은 커밋).

  .NET Framework의 TypeLibConverter를 쓰므로 Windows SDK(TlbImp)가 없어도 동작한다.
  pwsh(7)에서 호출되면 Windows PowerShell 5.1로 자동 재실행한다.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File scripts/rdp-typelib.ps1 -Mode Dump
  powershell -NoProfile -ExecutionPolicy Bypass -File scripts/rdp-typelib.ps1 -Mode Interop
#>
[CmdletBinding()]
param(
    [ValidateSet('Dump', 'Interop')]
    [string]$Mode = 'Dump',
    [string]$TypeLibPath = (Join-Path $env:SystemRoot 'System32\mstscax.dll'),
    [string]$OutFile
)

$ErrorActionPreference = 'Stop'

if ($PSVersionTable.PSEdition -ne 'Desktop') {
    $relaunch = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $PSCommandPath, '-Mode', $Mode, '-TypeLibPath', $TypeLibPath)
    if ($OutFile) { $relaunch += @('-OutFile', $OutFile) }
    & powershell.exe @relaunch
    exit $LASTEXITCODE
}

$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not $OutFile) {
    if ($Mode -eq 'Dump') { $OutFile = Join-Path $repoRoot 'docs\rdp\mstscax-api.md' }
    else { $OutFile = Join-Path $repoRoot 'lib\interop\MSTSCLib.dll' }
}
$OutFile = [System.IO.Path]::GetFullPath($OutFile)
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $OutFile) | Out-Null

Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

public sealed class RvTlbSink : ITypeLibImporterNotifySink
{
    private readonly string _dir;
    public RvTlbSink(string dir) { _dir = dir; }
    public void ReportEvent(ImporterEventKind eventKind, int eventCode, string eventMsg) { }
    public Assembly ResolveRef(object typeLib)
    {
        string name = Marshal.GetTypeLibName((ITypeLib)typeLib);
        if (string.Equals(name, "stdole", StringComparison.OrdinalIgnoreCase))
        {
            try { return Assembly.Load("stdole, Version=7.0.3300.0, Culture=neutral, PublicKeyToken=b03f5f7f11d50a3a"); }
            catch (Exception) { }
        }
        string path = Path.Combine(_dir, name + ".dll");
        var ab = new TypeLibConverter().ConvertTypeLibToAssembly(typeLib, path, TypeLibImporterFlags.None, this, null, null, null, null);
        ab.Save(Path.GetFileName(path));
        return ab;
    }
}

public static class RvTlb
{
    [DllImport("oleaut32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void LoadTypeLibEx(string szFile, int regKind, out ITypeLib pptlib);

    // 타입 라이브러리를 인터롭 어셈블리로 변환해 asmPath에 저장한다.
    public static void Convert(string tlbPath, string asmPath, string ns)
    {
        ITypeLib tlb;
        LoadTypeLibEx(tlbPath, 2 /* REGKIND_NONE */, out tlb);
        string dir = Path.GetDirectoryName(asmPath);
        var ab = new TypeLibConverter().ConvertTypeLibToAssembly(tlb, asmPath, TypeLibImporterFlags.None, new RvTlbSink(dir), null, null, ns, null);
        ab.Save(Path.GetFileName(asmPath));
    }

    private static readonly Dictionary<string, string> Aliases = new Dictionary<string, string>
    {
        {"System.Void","void"},{"System.Int32","int"},{"System.UInt32","uint"},{"System.Int16","short"},
        {"System.UInt16","ushort"},{"System.Int64","long"},{"System.UInt64","ulong"},{"System.Byte","byte"},
        {"System.SByte","sbyte"},{"System.Boolean","bool"},{"System.String","string"},{"System.Object","object"},
        {"System.Double","double"},{"System.Single","float"},{"System.Decimal","decimal"},{"System.DateTime","DateTime"}
    };

    private static string TypeName(Type t)
    {
        if (t.IsByRef) return TypeName(t.GetElementType());
        if (t.IsArray) return TypeName(t.GetElementType()) + "[]";
        string alias;
        if (t.FullName != null && Aliases.TryGetValue(t.FullName, out alias)) return alias;
        return t.Name;
    }

    private static string Params(ParameterInfo[] ps)
    {
        var parts = new List<string>();
        foreach (var p in ps)
        {
            string prefix = "";
            if (p.ParameterType.IsByRef) prefix = (p.IsOut && !p.IsIn) ? "out " : "ref ";
            parts.Add(prefix + TypeName(p.ParameterType) + " " + p.Name);
        }
        return string.Join(", ", parts.ToArray());
    }

    private static string DispId(MemberInfo m)
    {
        object[] a = m.GetCustomAttributes(typeof(DispIdAttribute), false);
        return a.Length == 0 ? "" : ((DispIdAttribute)a[0]).Value.ToString();
    }

    private static string Guid(Type t)
    {
        object[] a = t.GetCustomAttributes(typeof(GuidAttribute), false);
        return a.Length == 0 ? "" : ((GuidAttribute)a[0]).Value.ToUpperInvariant();
    }

    private static string ItfKind(Type t)
    {
        object[] a = t.GetCustomAttributes(typeof(InterfaceTypeAttribute), false);
        if (a.Length == 0) return "dual";
        switch (((InterfaceTypeAttribute)a[0]).Value)
        {
            case ComInterfaceType.InterfaceIsIDispatch: return "dispinterface";
            case ComInterfaceType.InterfaceIsIUnknown: return "IUnknown";
            default: return "dual";
        }
    }

    private sealed class Row { public string Key; public string Text; }

    private static List<Row> Members(Type itf)
    {
        var rows = new List<Row>();
        foreach (var p in itf.GetProperties().OrderBy(x => x.MetadataToken))
        {
            string idx = "";
            var ip = p.GetIndexParameters();
            if (ip.Length > 0) idx = "[" + Params(ip) + "]";
            string acc = (p.CanRead ? "get; " : "") + (p.CanWrite ? "set; " : "");
            string id = DispId(p);
            if (id.Length == 0 && p.GetGetMethod() != null) id = DispId(p.GetGetMethod());
            rows.Add(new Row
            {
                Key = "P:" + p.Name + ":" + TypeName(p.PropertyType),
                Text = "| 속성 | `" + TypeName(p.PropertyType) + " " + p.Name + idx + " { " + acc + "}` | " + id + " |"
            });
        }
        foreach (var m in itf.GetMethods().Where(x => !x.IsSpecialName).OrderBy(x => x.MetadataToken))
        {
            rows.Add(new Row
            {
                Key = "M:" + m.Name + "(" + string.Join(",", m.GetParameters().Select(x => TypeName(x.ParameterType)).ToArray()) + ")",
                Text = "| 메서드 | `" + TypeName(m.ReturnType) + " " + m.Name + "(" + Params(m.GetParameters()) + ")` | " + DispId(m) + " |"
            });
        }
        return rows;
    }

    private static bool IsEventPlumbing(Type t)
    {
        string n = t.Name;
        return n.EndsWith("_Event") || n.EndsWith("_SinkHelper") || n.EndsWith("_EventProvider") || n.EndsWith("EventHandler");
    }

    public static string Dump(string asmPath, string header)
    {
        Assembly asm = Assembly.LoadFile(asmPath);
        Type[] types = asm.GetTypes().Where(t => !IsEventPlumbing(t)).OrderBy(t => t.Name, StringComparer.Ordinal).ToArray();
        var sb = new StringBuilder();
        sb.Append(header);

        // ---- CoClasses (tlbimp: 인터페이스 X + 클래스 XClass)
        var coclasses = types.Where(t => t.IsClass && !t.IsAbstract && t.Name.EndsWith("Class") && Guid(t).Length > 0).ToArray();
        sb.AppendLine("## CoClass (생성 가능한 ActiveX 클래스)");
        sb.AppendLine();
        sb.AppendLine("| 이름 | CLSID | 기본 인터페이스 | 이벤트 소스 |");
        sb.AppendLine("| --- | --- | --- | --- |");
        foreach (var c in coclasses)
        {
            var itfs = c.GetInterfaces().Where(i => !IsEventPlumbing(i)).Select(i => i.Name).ToArray();
            object[] src = c.GetCustomAttributes(typeof(ComSourceInterfacesAttribute), false);
            string srcText = src.Length == 0 ? "" : ((ComSourceInterfacesAttribute)src[0]).Value.Replace("\0", " ").Trim();
            sb.AppendLine("| " + c.Name.Substring(0, c.Name.Length - 5) + " | {" + Guid(c) + "} | " + (itfs.Length > 0 ? itfs[0] : "") + " | " + srcText + " |");
        }
        sb.AppendLine();

        // ---- Interfaces (상속 체인은 '멤버 집합의 최대 부분집합'으로 추정해 신규 멤버만 표시)
        var itfTypes = types.Where(t => t.IsInterface).ToArray();
        var rowsOf = itfTypes.ToDictionary(t => t, t => Members(t));
        var keysOf = itfTypes.ToDictionary(t => t, t => new HashSet<string>(rowsOf[t].Select(r => r.Key)));
        sb.AppendLine("## 인터페이스");
        sb.AppendLine();
        sb.AppendLine("> 각 인터페이스는 '기반(추정)' 인터페이스 대비 **새로 추가된 멤버만** 나열한다. 전체 멤버는 기반 체인을 따라 합친다.");
        sb.AppendLine();
        foreach (var t in itfTypes)
        {
            var mine = keysOf[t];
            if (mine.Count == 0) continue; // coclass 인터페이스 등 멤버 없는 것은 생략
            Type best = null;
            foreach (var o in itfTypes)
            {
                if (o == t) continue;
                var os = keysOf[o];
                if (os.Count == 0 || os.Count >= mine.Count) continue;
                if (os.IsSubsetOf(mine) && (best == null || os.Count > keysOf[best].Count)) best = o;
            }
            sb.AppendLine("### " + t.Name);
            sb.AppendLine();
            sb.AppendLine("- IID: `{" + Guid(t) + "}` · 종류: " + ItfKind(t) + (best != null ? " · 기반(추정): `" + best.Name + "`" : ""));
            sb.AppendLine();
            sb.AppendLine("| 구분 | 시그니처 | DISPID |");
            sb.AppendLine("| --- | --- | --- |");
            HashSet<string> baseKeys = best != null ? keysOf[best] : new HashSet<string>();
            foreach (var r in rowsOf[t])
                if (!baseKeys.Contains(r.Key)) sb.AppendLine(r.Text);
            sb.AppendLine();
        }

        // ---- Enums
        sb.AppendLine("## 열거형");
        sb.AppendLine();
        foreach (var e in types.Where(t => t.IsEnum))
        {
            sb.AppendLine("### " + e.Name);
            sb.AppendLine();
            foreach (var f in e.GetFields(BindingFlags.Public | BindingFlags.Static))
                sb.AppendLine("- `" + f.Name + "` = " + System.Convert.ToInt64(f.GetRawConstantValue()));
            sb.AppendLine();
        }

        // ---- Structs
        var structs = types.Where(t => t.IsValueType && !t.IsEnum).ToArray();
        if (structs.Length > 0)
        {
            sb.AppendLine("## 구조체");
            sb.AppendLine();
            foreach (var s in structs)
            {
                sb.AppendLine("### " + s.Name);
                sb.AppendLine();
                foreach (var f in s.GetFields(BindingFlags.Public | BindingFlags.Instance))
                    sb.AppendLine("- `" + TypeName(f.FieldType) + " " + f.Name + "`");
                sb.AppendLine();
            }
        }
        return sb.ToString();
    }
}
'@

if (-not (Test-Path $TypeLibPath)) { throw "Type library not found: $TypeLibPath" }
$version = (Get-Item $TypeLibPath).VersionInfo.FileVersion

if ($Mode -eq 'Interop') {
    [RvTlb]::Convert($TypeLibPath, $OutFile, 'MSTSCLib')
    Write-Host "[rdp-typelib] interop assembly written: $OutFile (mstscax $version)"
    exit 0
}

# Dump: 임시 폴더에 변환 → 로드 → Markdown 생성
$tmp = Join-Path ([System.IO.Path]::GetTempPath()) ('rv-tlb-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
$asmPath = Join-Path $tmp 'MSTSCLib.dll'
[RvTlb]::Convert($TypeLibPath, $asmPath, 'MSTSCLib')

$progIds = Get-ChildItem Registry::HKEY_CLASSES_ROOT -ErrorAction SilentlyContinue |
    Where-Object { $_.PSChildName -like 'MsTscAx.MsTscAx*' } |
    ForEach-Object {
        $clsid = (Get-ItemProperty -Path ('Registry::HKEY_CLASSES_ROOT\' + $_.PSChildName + '\CLSID') -ErrorAction SilentlyContinue).'(default)'
        if ($clsid) { [pscustomobject]@{ ProgId = $_.PSChildName; Clsid = $clsid.ToUpperInvariant() } }
    } | Sort-Object { [int](($_.ProgId -split '\.')[-1]) }

$nl = "`r`n"
$header = '# MSTSCAX API 레퍼런스 (자동 생성)' + $nl + $nl +
    '> **손으로 수정하지 말 것.** `scripts/rdp-typelib.ps1 -Mode Dump` 로 재생성한다.' + $nl +
    "> 원본: ``$TypeLibPath`` · 파일 버전 $version · 생성일 $(Get-Date -Format 'yyyy-MM-dd')" + $nl +
    '> 용도: RDP 속성/메서드/이벤트 이름과 시그니처의 근거. 문서·코드에 쓰는 ActiveX 멤버는 반드시 이 파일에서 확인한다.' + $nl + $nl +
    '## 레지스트리 ProgID → CLSID (이 PC 기준)' + $nl + $nl +
    '| ProgID | CLSID |' + $nl + '| --- | --- |' + $nl
foreach ($p in $progIds) { $header += "| $($p.ProgId) | $($p.Clsid) |" + $nl }
$header += $nl

$md = [RvTlb]::Dump($asmPath, $header)
[System.IO.File]::WriteAllText($OutFile, $md, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "[rdp-typelib] API dump written: $OutFile ($([math]::Round($md.Length / 1KB)) KB, mstscax $version)"
