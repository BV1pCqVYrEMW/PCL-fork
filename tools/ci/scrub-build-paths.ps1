param(
    [Parameter(Mandatory = $true)]
    [string]$ExePath
)

$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath $ExePath)) {
    throw "找不到待清理的产物：$ExePath"
}

Add-Type -TypeDefinition @"
using System;
using System.IO;
using System.Text;

public static class BuildPathScrubber
{
    private static int ReplaceBytes(byte[] data, byte[] find, byte[] replacement)
    {
        int count = 0;
        int limit = data.Length - find.Length;
        for (int i = 0; i <= limit;)
        {
            bool match = true;
            for (int j = 0; j < find.Length; j++)
            {
                if (data[i + j] != find[j]) { match = false; break; }
            }
            if (match)
            {
                Array.Copy(replacement, 0, data, i, replacement.Length);
                count++;
                i += find.Length;
            }
            else
            {
                i++;
            }
        }
        return count;
    }

    public static int Scrub(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        string[] needles = new string[] { @"D:\a\", @"d:\a\" };
        int count = 0;
        foreach (string needle in needles)
        {
            byte[] u16 = Encoding.Unicode.GetBytes(needle);
            byte[] u16r = Encoding.Unicode.GetBytes(@".\__\");
            count += ReplaceBytes(data, u16, u16r);
            byte[] utf8 = Encoding.UTF8.GetBytes(needle);
            byte[] utf8r = Encoding.UTF8.GetBytes(@".\__\");
            count += ReplaceBytes(data, utf8, utf8r);
        }
        if (count > 0) File.WriteAllBytes(path, data);
        return count;
    }
}
"@

$count = [BuildPathScrubber]::Scrub($ExePath)
Write-Host "已清理 $count 处构建机绝对路径：$ExePath"
