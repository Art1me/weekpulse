Set fso = CreateObject("Scripting.FileSystemObject")
Set shell = CreateObject("WScript.Shell")
projectDir = fso.GetParentFolderName(WScript.ScriptFullName)
exePath = fso.BuildPath(projectDir, "src\WeekPulse\bin\Release\net8.0-windows\WeekPulse.exe")

shell.CurrentDirectory = projectDir
If fso.FileExists(exePath) Then
    shell.Run """" & exePath & """ --mode widget", 0, False
Else
    shell.Run "cmd.exe /c """ & fso.BuildPath(projectDir, "run_weekpulse.cmd") & """ --mode widget", 0, False
End If
