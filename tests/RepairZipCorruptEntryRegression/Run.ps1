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
        [IO.File]::WriteAllText($file,("synthetic $name " * 8))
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
    $wrong=Make-Archive 'wrong-content.zip' @('a.txt','b.txt')
    function Check([bool]$Condition,[string]$Label){
        if(!$Condition){throw "FAIL $Label"}
        Write-Host "PASS $Label"
    }

    # Change one byte of the first artificial entry's DEFLATE data only.
    # The ZIP local/central headers and second entry remain unchanged.
    $bytes=[IO.File]::ReadAllBytes($good)
    if([BitConverter]::ToUInt32($bytes,0) -ne 0x04034b50 -or
        [BitConverter]::ToUInt16($bytes,8) -ne 8){
        throw 'Fixture is not a DEFLATE ZIP local file header.'
    }
    $nameLength=[BitConverter]::ToUInt16($bytes,26)
    $extraLength=[BitConverter]::ToUInt16($bytes,28)
    if([Text.Encoding]::ASCII.GetString($bytes,30,$nameLength) -cne 'a.txt'){
        throw 'Unexpected synthetic first entry.'
    }
    $offset=30+$nameLength+$extraLength
    if($offset -ge $bytes.Length){throw 'Synthetic data offset out of bounds.'}
    # DEFLATE block type 3 is invalid. No expansion payload is created.
    $bytes[$offset]=7
    $corrupt=Join-Path $fixture.FullName 'corrupt-entry.zip'
    [IO.File]::WriteAllBytes($corrupt,$bytes)

    . (Read-Validator $Before)
    Check (Test-RepairZip $good) 'old valid A/B accepted'
    $archive=[IO.Compression.ZipFile]::OpenRead($corrupt)
    try{
        Check ($archive.Entries.Count -eq 2 -and
            $archive.Entries[0].FullName -ceq 'a.txt' -and
            $archive.Entries[1].FullName -ceq 'b.txt') 'corrupt fixture has readable ZIP directory and both entry names'
        Check ((Get-InputStreamHash $archive.Entries[1].Open()) -eq
            (Get-InputStreamHash ([IO.File]::OpenRead($all['b.txt'])))) 'uncorrupted second entry still hashes correctly'
        $entryThrew=$false
        try{[void](Get-InputStreamHash $archive.Entries[0].Open())}
        catch [IO.InvalidDataException]{$entryThrew=$true}
        Check $entryThrew 'actual corrupt entry hash read throws InvalidDataException'
    }finally{$archive.Dispose()}
    $threw=$false
    try{[void](Test-RepairZip $corrupt)}
    catch [IO.InvalidDataException]{$threw=$true}
    Check $threw 'RED baseline validator propagates corrupt-entry InvalidDataException'

    . (Read-Validator $After)
    Check (Test-RepairZip $good) 'GREEN valid A/B still accepted'
    Check (!(Test-RepairZip $corrupt)) 'GREEN corrupt entry classifies cache false'
    Check (!(Test-RepairZip $wrong)) 'GREEN readable changed content remains false'
    [IO.File]::Delete($all['a.txt'])
    $ioThrew=$false
    try{[void](Test-RepairZip $good)}
    catch [IO.FileNotFoundException]{$ioThrew=$true}
    Check $ioThrew 'GREEN independent source file IO still propagates'
    Write-Host 'REPAIR_ZIP_CORRUPT_ENTRY_REGRESSION_PASS 9 assertions'
}finally{
    $fixture.Delete($true)
}
