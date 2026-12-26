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

    . (Read-Validator $Before)
    Check (Test-RepairZip $good) 'old valid A/B accepted'
    Check (Test-RepairZip $duplicate) 'RED reproduced: duplicate A masks missing B'
    Check (!(Test-RepairZip $unknown)) 'old unknown entry rejected'
    Check (!(Test-RepairZip $wrong)) 'old wrong content rejected'
    Check (!(Test-RepairZip $missing)) 'old missing entry rejected'

    . (Read-Validator $After)
    Check (Test-RepairZip $good) 'GREEN valid A/B accepted'
    Check (!(Test-RepairZip $duplicate)) 'GREEN duplicate A missing B rejected'
    Check (!(Test-RepairZip $unknown)) 'GREEN unknown entry rejected'
    Check (!(Test-RepairZip $wrong)) 'GREEN wrong content rejected'
    Check (!(Test-RepairZip $missing)) 'GREEN missing entry rejected'
    Write-Host 'REPAIR_ZIP_SYNTHETIC_REGRESSION_PASS 10 assertions'
}finally{
    $fixture.Delete($true)
}
