@echo off
rem Starts OscStats.exe elevated so desktop-mode FPS (ETW) works.
rem Uses the \\server\share path, because elevated programs can't see mapped drive letters like Z:.
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$p=(Resolve-Path -LiteralPath '%~dp0OscStats.exe').ProviderPath; $d=Get-PSDrive -Name $p.Substring(0,1) -ErrorAction SilentlyContinue; if($d -and $d.DisplayRoot){$p=$d.DisplayRoot.TrimEnd('\')+$p.Substring(2)}; Start-Process -Verb RunAs -FilePath $p -WorkingDirectory (Split-Path $p)"
