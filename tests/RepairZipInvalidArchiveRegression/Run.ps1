#requires -Version 7.2
param(
    [Parameter(Mandatory)][string]$Before,
    [Parameter(Mandatory)][string]$After
)
$ErrorActionPreference='Stop'

# Load only the exact two named functions from each source's syntax tree.
# The script's top-level resource discovery and copy logic never runs.
function Read-Validator([string]$Source) {
    $tokens=$null
    $errors=$null
    $ast=[System.Management.Automation.Language.Parser]::ParseFile($Source,[ref]$tokens,[ref]$errors)
    if($errors.Count){throw 'Source parse failed.'}
    $names=@('Get-InputStreamHash','Test-RepairZip')
    $definitions=@()
    foreach($name in $names){
        $found=@($ast.FindAll({
            param($node)
            $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
            $node.Name -ceq $name
        },$false))
        if($found.Count -ne 1){throw "Expected exactly one function: $name"}
        $definitions+=$found[0].Extent.Text
    }
    return [ScriptBlock]::Create($definitions -join "`n")
}

$fixture=[IO.Directory]::CreateTempSubdirectory('repair-zip-audit-')
try{
    $all=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach($name in @('a.txt','b.txt')){
        $file=Join-Path $fixture.FullName $name
        [IO.File]::WriteAllText($file,"synthetic $name")
        $all.Add($name,$file)
    }
    function Make-Archive([string]$Name,[string[]]$Entries){
        $zip=Join-Path $fixture.FullName $Name
        $archive=[IO.Compression.ZipFile]::Open($zip,'Create')
        try{
            foreach($entryName in $Entries){
                $entry=$archive.CreateEntry($entryName)
                $stream=$entry.Open()
                try{
                    $text=if($entryName -eq 'a.txt'){[IO.File]::ReadAllText($all['a.txt'])}else{[IO.File]::ReadAllText($all['b.txt'])}
                    if($Name -eq 'wrong-content.zip' -and $entryName -eq 'b.txt'){$text='wrong'}
                    $bytes=[Text.Encoding]::UTF8.GetBytes($text)
                    $stream.Write($bytes,0,$bytes.Length)
                }finally{$stream.Dispose()}
            }
        }finally{$archive.Dispose()}
        return $zip
    }
    $good=Make-Archive 'good.zip' @('a.txt','b.txt')
    $duplicate=Make-Archive 'duplicate.zip' @('a.txt','a.txt')
    $unknown=Make-Archive 'unknown.zip' @('a.txt','unknown.txt')
    $wrong=Make-Archive 'wrong-content.zip' @('a.txt','b.txt')
    $missing=Make-Archive 'missing.zip' @('a.txt')

    function Check([bool]$Condition,[string]$Label){
        if(!$Condition){throw "FAIL $Label"}
        Write-Host "PASS $Label"
    }

    $invalid=Join-Path $fixture.FullName 'not-an-archive.zip'
    [IO.File]::WriteAllText($invalid,'synthetic text, not a zip')
    $truncated=Join-Path $fixture.FullName 'truncated.zip'
    $completeBytes=[IO.File]::ReadAllBytes($good)
    [byte[]]$prefix=$completeBytes[0..9]
    [IO.File]::WriteAllBytes($truncated,$prefix)

    . (Read-Validator $Before)
    Check (Test-RepairZip $good) 'old valid A/B accepted'
    foreach($bad in @($invalid,$truncated)){
        $threw=$false
        try{[void](Test-RepairZip $bad)}
        catch [IO.InvalidDataException]{$threw=$true}
        Check $threw "RED original validator throws InvalidDataException: $([IO.Path]::GetFileName($bad))"
    }

    . (Read-Validator $After)
    Check (Test-RepairZip $good) 'GREEN valid A/B accepted'
    Check (!(Test-RepairZip $invalid)) 'GREEN non-zip cache classified false'
    Check (!(Test-RepairZip $truncated)) 'GREEN truncated cache classified false'
    Check (!(Test-RepairZip $wrong)) 'GREEN wrong content remains false'
    Check (!(Test-RepairZip $duplicate)) 'GREEN duplicate entry remains false'
    Check (!(Test-RepairZip $unknown)) 'GREEN unknown entry remains false'
    Check (!(Test-RepairZip $missing)) 'GREEN missing entry remains false'
    # A real independent source-file IO error must still propagate.
    [IO.File]::Delete($all['a.txt'])
    $ioThrew=$false
    try{[void](Test-RepairZip $good)}
    catch [IO.FileNotFoundException]{$ioThrew=$true}
    Check $ioThrew 'GREEN unrelated source IO error still propagates'
    Write-Host 'REPAIR_ZIP_INVALID_ARCHIVE_REGRESSION_PASS 11 assertions'
}finally{
    $fixture.Delete($true)
}
