# Builds a self-contained x64 MSI from a published FlashTool directory.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PublishDirectory,
    [Parameter(Mandatory)][ValidateSet('8', '10')][string]$DotNetMajor,
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$ProductVersion = '0.1.0',
    [string]$WixPath = 'wix',
    [string]$OutputPath
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$version = [version]$ProductVersion
if ($version.Major -gt 255 -or $version.Minor -gt 255 -or $version.Build -gt 65535) {
    throw 'MSI version limits: major/minor <= 255, build <= 65535.'
}
$publish = (Resolve-Path -LiteralPath $PublishDirectory).Path
if (-not (Test-Path -LiteralPath (Join-Path $publish 'FlashTool.exe') -PathType Leaf)) {
    throw 'The publish directory must contain FlashTool.exe.'
}
if (-not $OutputPath) { $OutputPath = "artifacts/FlashTool-net$DotNetMajor-win-x64.msi" }
$output = [IO.Path]::GetFullPath($OutputPath)
$outputDirectory = Split-Path -Parent $output
New-Item -ItemType Directory -Force -Path $outputDirectory | Out-Null
$wxsPath = Join-Path $outputDirectory "FlashTool-net$DotNetMajor.wxs"
$upgradeCodes = @{
    '8' = '{0F2AF425-B1EC-43B1-80CA-BC0055A7BAA8}'
    '10' = '{C20489E1-942B-4717-8793-59DF9562B680}'
}
$ns = 'http://wixtoolset.org/schemas/v4/wxs'
$uiNs = 'http://wixtoolset.org/schemas/v4/wxs/ui'
$doc = [xml]"<Wix xmlns='$ns' xmlns:ui='$uiNs'/>"
function Add-Element($Parent, [string]$Name, [hashtable]$Attributes = @{}) {
    $node = $doc.CreateElement($Name, $ns)
    foreach ($key in $Attributes.Keys) { $node.SetAttribute($key, [string]$Attributes[$key]) }
    [void]$Parent.AppendChild($node)
    return $node
}
function Get-StableId([string]$Prefix, [string]$RelativePath) {
    $bytes = [Text.Encoding]::UTF8.GetBytes("net${DotNetMajor}/$($RelativePath.ToLowerInvariant())")
    $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
    return "$Prefix$hash"
}
$package = Add-Element $doc.DocumentElement 'Package' @{
    Name = "FlashTool (.NET $DotNetMajor)"; Manufacturer = 'FlashTool'; Version = $ProductVersion
    UpgradeCode = $upgradeCodes[$DotNetMajor]; Scope = 'perMachine'; Language = '1033'
}
# A pre-release and its final release share the MSI version (see release.yml): let one replace the other.
[void](Add-Element $package 'MajorUpgrade' @{
    DowngradeErrorMessage = 'A newer version of this FlashTool variant is already installed.'; AllowSameVersionUpgrades = 'yes'
})
[void](Add-Element $package 'MediaTemplate' @{ EmbedCab = 'yes' })
[void](Add-Element $package 'Icon' @{ Id = 'FlashTool.exe'; SourceFile = (Join-Path $PSScriptRoot '../src/FlashTool.App/Assets/app.ico') })
[void](Add-Element $package 'Property' @{ Id = 'ARPPRODUCTICON'; Value = 'FlashTool.exe' })
$wixUi = $doc.CreateElement('ui', 'WixUI', $uiNs)
$wixUi.SetAttribute('Id', 'WixUI_InstallDir')
$wixUi.SetAttribute('InstallDirectory', 'INSTALLFOLDER')
[void]$package.AppendChild($wixUi)
[void](Add-Element $package 'UIRef' @{ Id = 'WixUI_ErrorProgressText' })
# The repository has no product EULA. Skip WiX's placeholder license page.
# For NewDialog events Windows Installer uses the last matching event.
$ui = Add-Element $package 'UI'
[void](Add-Element $ui 'Publish' @{
    Dialog = 'WelcomeDlg'; Control = 'Next'; Event = 'NewDialog'; Value = 'InstallDirDlg'
    Order = '3'; Condition = 'NOT Installed'
})
[void](Add-Element $ui 'Publish' @{
    Dialog = 'InstallDirDlg'; Control = 'Back'; Event = 'NewDialog'; Value = 'WelcomeDlg'
    Order = '3'; Condition = '1'
})
$programFiles = Add-Element $package 'StandardDirectory' @{ Id = 'ProgramFiles64Folder' }
$install = Add-Element $programFiles 'Directory' @{ Id = 'INSTALLFOLDER'; Name = "FlashTool-net$DotNetMajor" }
$menu = Add-Element $package 'StandardDirectory' @{ Id = 'ProgramMenuFolder' }
$appMenu = Add-Element $menu 'Directory' @{ Id = 'ApplicationProgramsFolder'; Name = "FlashTool (.NET $DotNetMajor)" }
$desktop = Add-Element $package 'StandardDirectory' @{ Id = 'DesktopFolder' }
$feature = Add-Element $package 'Feature' @{ Id = 'MainFeature'; Title = 'FlashTool'; Level = '1' }
$directories = @{ '' = $install }
$exeFileId = $null
function Get-DirectoryNode([string]$RelativePath) {
    if ($directories.ContainsKey($RelativePath)) { return $directories[$RelativePath] }
    $parentPath = [IO.Path]::GetDirectoryName($RelativePath)
    if (-not $parentPath) { $parentPath = '' }
    $parentNode = Get-DirectoryNode $parentPath
    $node = Add-Element $parentNode 'Directory' @{
        Id = (Get-StableId 'D' $RelativePath); Name = [IO.Path]::GetFileName($RelativePath)
    }
    $directories[$RelativePath] = $node
    return $node
}
foreach ($file in (Get-ChildItem -LiteralPath $publish -File -Recurse | Sort-Object FullName)) {
    $relative = [IO.Path]::GetRelativePath($publish, $file.FullName)
    $parentPath = [IO.Path]::GetDirectoryName($relative)
    if (-not $parentPath) { $parentPath = '' }
    $parentNode = Get-DirectoryNode $parentPath
    $componentId = Get-StableId 'C' $relative
    $component = Add-Element $parentNode 'Component' @{ Id = $componentId; Guid = '*'; Bitness = 'always64' }
    $fileNode = Add-Element $component 'File' @{
        Id = (Get-StableId 'F' $relative); Source = $file.FullName; KeyPath = 'yes'
    }
    if ($relative -eq 'FlashTool.exe') { $exeFileId = $fileNode.GetAttribute('Id') }
    # The Start menu shortcut is authored below with an explicit exe target and icon index.
    [void](Add-Element $feature 'ComponentRef' @{ Id = $componentId })
}
$menuComponent = Add-Element $appMenu 'Component' @{ Id = 'MenuCleanup'; Guid = '*'; Bitness = 'always64' }
[void](Add-Element $menuComponent 'Shortcut' @{
    Id = 'StartMenuShortcut'; Name = "FlashTool (.NET $DotNetMajor)"
    Target = '[INSTALLFOLDER]FlashTool.exe'; WorkingDirectory = 'INSTALLFOLDER'
    Icon = 'FlashTool.exe'; IconIndex = '0'; Advertise = 'no'
})
[void](Add-Element $menuComponent 'RemoveFolder' @{ Id = 'RemoveAppMenu'; On = 'uninstall' })
[void](Add-Element $menuComponent 'RegistryValue' @{
    Root = 'HKCU'; Key = "Software\FlashTool\Installer\net$DotNetMajor"; Name = 'Installed'
    Type = 'integer'; Value = '1'; KeyPath = 'yes'
})
[void](Add-Element $feature 'ComponentRef' @{ Id = 'MenuCleanup' })
$desktopComponent = Add-Element $desktop 'Component' @{ Id = 'DesktopShortcutComponent'; Guid = '*'; Bitness = 'always64' }
[void](Add-Element $desktopComponent 'Shortcut' @{
    Id = 'DesktopShortcut'; Name = "FlashTool (.NET $DotNetMajor)"
    Target = '[INSTALLFOLDER]FlashTool.exe'; WorkingDirectory = 'INSTALLFOLDER'
    Icon = 'FlashTool.exe'; IconIndex = '0'; Advertise = 'no'
})
[void](Add-Element $desktopComponent 'RegistryValue' @{
    Root = 'HKCU'; Key = "Software\FlashTool\Installer\net$DotNetMajor"; Name = 'DesktopShortcutInstalled'
    Type = 'integer'; Value = '1'; KeyPath = 'yes'
})
[void](Add-Element $feature 'ComponentRef' @{ Id = 'DesktopShortcutComponent' })

# "Open with FlashTool" in the Explorer context menu. The program writes it itself (see ExplorerMenu.cs), for all users
# under HKLM\Software\Classes, so that the settings page and the installer share one record of it. FlashTool.exe requires
# elevation, so it cannot be started from the last page of the wizard (that runs without it): the choice is a checkbox on
# a page before the installation, and deferred actions start "FlashTool.exe --register-explorer-menu" (or
# "--unregister-explorer-menu" when the product is removed) as LocalSystem, after the files are in place.
if (-not $exeFileId) { throw 'FlashTool.exe was not added to the package.' }
foreach ($action in @(
    @{ Id = 'RegisterExplorerMenu'; Switch = '--register-explorer-menu' },
    @{ Id = 'UnregisterExplorerMenu'; Switch = '--unregister-explorer-menu' },
    @{ Id = 'UnregisterExplorerMenuUnchecked'; Switch = '--unregister-explorer-menu' }
)) {
    [void](Add-Element $package 'CustomAction' @{
        Id = $action.Id; FileRef = $exeFileId; ExeCommand = $action.Switch
        Execute = 'deferred'; Impersonate = 'no'; Return = 'ignore'
    })
}
# EXPLORERMENU = "1": add the item. A silent installation adds it only when EXPLORERMENU=1 is given and leaves an
# existing item as it is. With the wizard, unchecking the box removes it (EXPLORERMENU_ASKED tells the two apart).
# An upgrade keeps the item: the old product is removed without its action, and the new one is installed in its folder.
$executeSequence = Add-Element $package 'InstallExecuteSequence'
[void](Add-Element $executeSequence 'Custom' @{
    Action = 'RegisterExplorerMenu'; After = 'InstallFiles'
    Condition = 'NOT REMOVE~="ALL" AND EXPLORERMENU="1"'
})
[void](Add-Element $executeSequence 'Custom' @{
    Action = 'UnregisterExplorerMenuUnchecked'; After = 'RegisterExplorerMenu'
    Condition = 'NOT REMOVE~="ALL" AND EXPLORERMENU_ASKED="1" AND NOT EXPLORERMENU="1"'
})
[void](Add-Element $executeSequence 'Custom' @{
    Action = 'UnregisterExplorerMenu'; Before = 'RemoveFiles'
    Condition = 'REMOVE~="ALL" AND NOT UPGRADINGPRODUCTCODE'
})
[void](Add-Element $package 'Property' @{ Id = 'EXPLORERMENU'; Secure = 'yes' })
[void](Add-Element $package 'Property' @{ Id = 'EXPLORERMENU_ASKED'; Secure = 'yes' })
$menuState = Add-Element $package 'Property' @{ Id = 'EXPLORERMENU_FOUND' }
[void](Add-Element $menuState 'RegistrySearch' @{
    Id = 'ExplorerMenuSearch'; Root = 'HKLM'; Key = 'Software\FlashTool\ExplorerMenu'; Name = 'Executable'
    Type = 'raw'; Bitness = 'always64'
})
# The box is checked on a new installation; on an upgrade it shows whether the item is there now.
[void](Add-Element $package 'SetProperty' @{
    Id = 'EXPLORERMENU'; Value = '1'; Before = 'CostInitialize'; Sequence = 'ui'
    Condition = 'NOT Installed AND NOT EXPLORERMENU AND (NOT WIX_UPGRADE_DETECTED OR EXPLORERMENU_FOUND)'
})
[void](Add-Element $package 'SetProperty' @{
    Id = 'EXPLORERMENU_ASKED'; Value = '1'; Before = 'CostInitialize'; Sequence = 'ui'; Condition = 'NOT Installed'
})
# The page: InstallDirDlg -> ExplorerMenuDlg -> VerifyReadyDlg. For NewDialog events Windows Installer uses the last
# matching event, so these override the ones of WixUI_InstallDir (Order 4 and 1).
$dialog = Add-Element $ui 'Dialog' @{ Id = 'ExplorerMenuDlg'; Width = '370'; Height = '270'; Title = '!(loc.InstallDirDlg_Title)' }
[void](Add-Element $dialog 'Control' @{
    Id = 'Next'; Type = 'PushButton'; X = '236'; Y = '243'; Width = '56'; Height = '17'; Default = 'yes'; Text = '!(loc.WixUINext)'
})
[void](Add-Element $dialog 'Control' @{
    Id = 'Back'; Type = 'PushButton'; X = '180'; Y = '243'; Width = '56'; Height = '17'; Text = '!(loc.WixUIBack)'
})
$cancel = Add-Element $dialog 'Control' @{
    Id = 'Cancel'; Type = 'PushButton'; X = '304'; Y = '243'; Width = '56'; Height = '17'; Cancel = 'yes'; Text = '!(loc.WixUICancel)'
}
[void](Add-Element $cancel 'Publish' @{ Event = 'SpawnDialog'; Value = 'CancelDlg' })
[void](Add-Element $dialog 'Control' @{
    Id = 'BannerBitmap'; Type = 'Bitmap'; X = '0'; Y = '0'; Width = '370'; Height = '44'; TabSkip = 'no'; Text = '!(loc.InstallDirDlgBannerBitmap)'
})
[void](Add-Element $dialog 'Control' @{ Id = 'BannerLine'; Type = 'Line'; X = '0'; Y = '44'; Width = '370'; Height = '0' })
[void](Add-Element $dialog 'Control' @{ Id = 'BottomLine'; Type = 'Line'; X = '0'; Y = '234'; Width = '370'; Height = '0' })
[void](Add-Element $dialog 'Control' @{
    Id = 'Title'; Type = 'Text'; X = '15'; Y = '6'; Width = '200'; Height = '15'; Transparent = 'yes'; NoPrefix = 'yes'
    Text = '{\WixUI_Font_Title}Windows Explorer'
})
[void](Add-Element $dialog 'Control' @{
    Id = 'Description'; Type = 'Text'; X = '25'; Y = '23'; Width = '280'; Height = '15'; Transparent = 'yes'; NoPrefix = 'yes'
    Text = 'Choose how FlashTool appears in Explorer.'
})
[void](Add-Element $dialog 'Control' @{
    Id = 'ExplorerMenuCheckBox'; Type = 'CheckBox'; X = '20'; Y = '60'; Width = '330'; Height = '18'
    Property = 'EXPLORERMENU'; CheckBoxValue = '1'; Text = 'Add "Open with FlashTool" to the context menu of disk images'
})
[void](Add-Element $dialog 'Control' @{
    Id = 'ExplorerMenuHint'; Type = 'Text'; X = '37'; Y = '82'; Width = '313'; Height = '80'; NoPrefix = 'yes'
    Text = 'For img, iso, bin, raw, dd, wic, xz, gz, zst, bz2, zip and 7z files, for all users of this computer. The default programs of these files do not change. The list of extensions can be changed and the item turned off later in FlashTool: Settings, Windows Explorer.'
})
[void](Add-Element $ui 'Publish' @{
    Dialog = 'InstallDirDlg'; Control = 'Next'; Event = 'NewDialog'; Value = 'ExplorerMenuDlg'
    Order = '5'; Condition = 'WIXUI_DONTVALIDATEPATH OR WIXUI_INSTALLDIR_VALID="1"'
})
[void](Add-Element $ui 'Publish' @{
    Dialog = 'ExplorerMenuDlg'; Control = 'Back'; Event = 'NewDialog'; Value = 'InstallDirDlg'; Order = '1'; Condition = '1'
})
[void](Add-Element $ui 'Publish' @{
    Dialog = 'ExplorerMenuDlg'; Control = 'Next'; Event = 'NewDialog'; Value = 'VerifyReadyDlg'; Order = '1'; Condition = '1'
})
[void](Add-Element $ui 'Publish' @{
    Dialog = 'VerifyReadyDlg'; Control = 'Back'; Event = 'NewDialog'; Value = 'ExplorerMenuDlg'
    Order = '3'; Condition = 'NOT Installed'
})
$doc.Save($wxsPath)
& $WixPath build $wxsPath -arch x64 -ext WixToolset.UI.wixext -culture en-US -o $output
if ($LASTEXITCODE -ne 0) { throw "WiX build failed with exit code $LASTEXITCODE." }
if (-not (Test-Path -LiteralPath $output -PathType Leaf)) { throw 'WiX did not create an MSI.' }
Write-Host "Created $output"
