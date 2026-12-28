# Read only the production names. Reject unfamiliar Bicep shapes rather than
# silently dropping settings when the module or parameter syntax changes.
$ErrorActionPreference = 'Stop'
$module = Get-Content -Raw -LiteralPath 'infra/modules/functions.bicep'
$params = Get-Content -Raw -LiteralPath 'infra/parameters/prod.bicepparam'

# The conditional tail is for dev-only contact seeding.
$settings = [regex]::Match($module, '(?sx)
    appSettings:\s*concat\(\[(.*?)\],\s*validAudiencesAppSettings,\s*
    \(enableContactTestSeeding\s*\?\s*\[[^\]]*\]\s*:\s*\[\]\)\s*\)')
$body = $settings.Groups[1].Value -replace '(?m)^\s*//[^\r\n]*', ''
$entry = [regex]"\{\s*name:\s*'([A-Za-z0-9_]+)'\s+value:[^\r\n]+\r?\n\s*\}"
$names = $entry.Matches($body)
if (!$names.Count -or $entry.Replace($body, '').Trim()) {
    throw 'Cannot derive all required app setting names from functions.bicep. Check the appSettings layout.'
}
foreach ($match in $names) { $match.Groups[1].Value }

# The .NET configuration binder consumes one setting per production audience.
$indexed = [regex]::Match($module, '(?x)
    var\s+validAudiencesAppSettings\s*=\s*\[for\s+\(audience,\s*index\)\s+in\s+entraExternalIdValidAudiences:\s*
    \{\s*name:\s*''([A-Za-z0-9_]+)\$\{index\}''')
$audiences = [regex]::Match($params, '(?s)param entraExternalIdValidAudiences\s*=\s*\[(.*?)\]').Groups[1].Value
$literal = [regex]"'[^'\r\n]+'"
$count = $literal.Matches($audiences).Count
if (!$indexed.Success -or !$count -or $literal.Replace($audiences, '').Trim()) {
    throw 'Cannot derive indexed app setting names. Check functions.bicep and the production audience list.'
}
for ($i = 0; $i -lt $count; $i++) { $indexed.Groups[1].Value + $i }
