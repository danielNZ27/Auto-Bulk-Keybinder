$ErrorActionPreference='Stop'
$managed=$env:CSII_MANAGEDPATH
foreach($lib in 'UnityEngine.CoreModule','Unity.InputSystem','Unity.Entities','Unity.Mathematics','Unity.Collections','Unity.Burst','Colossal.Core','Colossal.Logging','Colossal.Localization','Colossal.IO.AssetDatabase','Colossal.UI','Colossal.UI.Binding','Colossal.AssetPipeline','Colossal.PSI.Common','Game'){
[void][System.Reflection.Assembly]::LoadFrom("$managed\$lib.dll")
}
$assembly=[System.Reflection.Assembly]::LoadFrom((Resolve-Path (Join-Path $PSScriptRoot '..\AutoKeybinder\bin\Release\net48\AutoKeybinder.dll')))

# Exercise real Game.dll option builders without starting a Unity world.
$mod = [AutoKeybinder.Mod]::new()
$pref = [AutoKeybinder.Preferences]::new($mod)
if (-not $pref.ProtectCustom) { throw 'New profiles must lock custom bindings' }
$pref.ProtectCustom = $false
$pref.SetDefaults()
if (-not $pref.FillEmpty -or -not $pref.Resolve -or -not $pref.ProtectCustom -or $pref.RunOnLoad) { throw 'Unexpected defaults' }
$session = $pref.GetType().GetField('Session','Instance, NonPublic').GetValue($pref)
$sample = [Game.Input.ProxyBinding]::new('Example.Map','ToolToggle',[Game.Input.ActionComponent]::Press,'binding',[Game.Input.CompositeInstance]::new('Button'))
$sample.device = [Game.Input.InputManager+DeviceType]::Keyboard
$sample.path = '<Keyboard>/t'
$other = [Game.Input.ProxyBinding]::new('Other.Map','Hotkey',[Game.Input.ActionComponent]::Press,'binding',[Game.Input.CompositeInstance]::new('Button'))
$other.device = $sample.device
$other.path = $sample.path
if (![Game.Input.ProxyBinding]::ConflictsWith($sample, $other, $true)) { throw 'Expected a native conflict' }
$ctrl = [Activator]::CreateInstance([Game.Input.ProxyModifier])
$ctrl.m_Path = '<Keyboard>/ctrl'
$ctrl.m_Component = $other.component
$ctrl.m_Name = 'modifier'
$other.modifiers = [Game.Input.ProxyModifier[]]@($ctrl)
if ([Game.Input.ProxyBinding]::ConflictsWith($sample, $other, $true)) { throw 'Modifier did not disambiguate shortcut' }
$chord = $assembly.GetType('AutoKeybinder.Catalog').GetMethod('Read').Invoke($null, @($other))
if ($chord.ToString() -ne 'Ctrl + T') { throw 'Incorrect chord decoding' }
Write-Output 'PASS  Native conflict comparison and keyboard modifier decoding'
# Reproduce the two Anarchy tool contexts recorded in the game UI log.
$shift = [Activator]::CreateInstance([Game.Input.ProxyModifier])
$shift.m_Path = '<Keyboard>/shift'
$shift.m_Component = $other.component
$shift.m_Name = 'modifier'
$bindings = foreach ($index in 3,19,3) {
    $contexts = [Game.Input.Usages]::defaultUsages.Copy($false)
    foreach ($flag in @($contexts)) { $contexts[$flag] = $false }
    $contexts[$index] = $true
    $source = [Game.Input.CompositeInstance]::new('Button')
    $source.usages = $contexts
    $b = [Game.Input.ProxyBinding]::new('Example.Map',"Tool$index",[Game.Input.ActionComponent]::Press,'binding',$source)
    $b.device = $sample.device
    $b.path = '<Keyboard>/s'
    $b.modifiers = [Game.Input.ProxyModifier[]]@($ctrl,$shift)
    $b
}
if ([Game.Input.ProxyBinding]::ConflictsWith($bindings[0],$bindings[1],$true) -or
    ![Game.Input.ProxyBinding]::ConflictsWith($bindings[0],$bindings[2],$true)) {
    throw 'Unexpected conflict result for shared Ctrl+Shift+S'
}
Write-Output 'PASS  Game.dll permits Ctrl+Shift+S across tool contexts 3 and 19, detects overlap within 3'
$entry = [Activator]::CreateInstance($assembly.GetType('AutoKeybinder.Entry'))
$entry.Owner = $pref
$entry.Label = 'Toggle tool'
$entry.ModName = 'Example'
$entry.Group = 'Map0'
$entry.Binding = $sample
$entry.Present = $true
$catalog = $assembly.GetType('AutoKeybinder.Catalog')
$entry.Id = $catalog.GetMethod('Identity').Invoke($null, @($sample))
$suggestion = $sample.Copy()
$suggestion.path = '<Keyboard>/y'
$entry.Pending = $catalog.GetMethod('Read').Invoke($null, @($suggestion))
$entry.Suggested = $entry.Pending
# Supply a public property with the same shape as a mod shortcut.
Add-Type -TypeDefinition 'public class SampleProperty { public Game.Input.ProxyBinding Toggle { get; set; } }' -ReferencedAssemblies "$managed\Game.dll","$managed\Colossal.UI.Binding.dll","$PSHOME\ref\mscorlib.dll"
$property = [Game.UI.Menu.AutomaticSettings+ProxyProperty]::new([SampleProperty].GetProperty('Toggle'))
$entry.Source = [Game.UI.Menu.AutomaticSettings+SettingItemData]::new([Game.UI.Menu.AutomaticSettings+WidgetType]::KeyBinding,$pref,$property,'Sample')
$session.Rows.Add($entry)
foreach ($pass in 1,2) {
    $page = $pref.GetPageData($pref.id,$true)
    $page.SortTabs()
    if (($page.tabs.id -join ',') -ne 'Plan,Library') { throw 'Wrong tabs' }
    $widgets = @($page.tabs | ForEach-Object { $_.items } | ForEach-Object { $_.widget } | Where-Object { $_ })
    $review = @($widgets | Where-Object { $_.path -like '*.Review.*' })
    $fields = @($widgets | Where-Object { $_ -is [Game.UI.Menu.InputBindingField] })
    $buttons = @($widgets | Where-Object { $_ -is [Game.UI.Widgets.ButtonRow] })
    if ($review.Count -ne 1 -or $fields.Count -ne 2) { throw 'Expected two native shortcut fields' }
    if ($buttons.Count -ne 2 -or $buttons[0].children.Count -ne 4) { throw 'Unexpected action grouping' }
    $draft = $review[0].GetValue()
    if ($draft.path -ne '<Keyboard>/y' -or !$draft.usages.isNone -or $sample.usages.isNone) { throw 'Preview must be isolated' }
    if ($review[0].displayName.value -notmatch 'Current\s+T$') { throw 'Missing current shortcut label' }
    if ($review[0].descriptionAction.Invoke().value -notmatch 'Proposed key\s+·\s+Y') { throw 'Missing proposed key in tooltip' }
    $draft.path = '<Keyboard>/leftArrow'
    $review[0].SetValue($draft)
    if (!$session.HasEdits -or $entry.Binding.path -ne '<Keyboard>/t') { throw 'Edit touched a live key or was lost' }
    $review[0].SetValue($draft.original)
    if ($session.HasEdits) { throw 'Reset did not restore the proposed key' }
    $draft.path = ''
    $review[0].SetValue($draft)
    if (!$session.HasEdits) { throw 'Clear did not stage a skip' }
    $pref.DiscardEdits = $true
    if ($session.HasEdits -or $entry.Binding.path -ne '<Keyboard>/t') { throw 'Failed to discard edits' }
    if ($page.groupToShowName -notcontains 'Map0') { throw 'Missing mod group' }
    $language = [Activator]::CreateInstance($assembly.GetType('AutoKeybinder.English'),@($pref))
    $entries = $language.ReadEntries($null,$null)
    if ($entries[$pref.GetSettingsLocaleID()] -ne 'Auto/Bulk Keybinder') { throw 'Incorrect mod name' }
    $notice = @($widgets | Where-Object { $_ -is [Game.UI.Widgets.MultilineText] })
    if ($notice.Count -ne 1 -or !$notice[0].helpBox) { throw 'Missing preview help box' }
    $guide = $entries[$notice[0].displayName.id]
    if ($guide -notmatch 'proposals' -or $guide -notmatch 'current shortcut' -or $guide -notmatch 'Apply changes') {
        throw 'The preview must explain when proposals take effect'
    }
    if ($entries[$pref.GetOptionGroupLocaleID('Map0')] -ne 'Example') { throw 'Incorrect group caption' }
    foreach ($item in $page.tabs[0].items + $page.tabs[1].items) {
        if ($item.property.name -eq 'Toggle') { continue }
        if (!$entries.ContainsKey($pref.GetOptionLabelLocaleID($item.property.name))) { throw "No label for $($item.path)" }
        if (!$entries.ContainsKey($pref.GetOptionDescLocaleID($item.property.name))) { throw "No hint for $($item.path)" }
    }
    Write-Output "PASS  Native options pass $pass with $($widgets.Count) widgets, two tabs and localized controls"
}
