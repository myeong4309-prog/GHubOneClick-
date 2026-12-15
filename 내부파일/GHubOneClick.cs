using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class Program
{
    private const string AppTitle = "G HUB 원클릭 실행기";
    private const string MutexName = @"Local\GHUB_CSharp_OneClick_Launcher_v2";
    private static readonly string[] TargetNames = { "lghub", "lghub_agent", "lghub_updater" };
    private const int FirstStageDetectionTimeoutSeconds = 180;
    private const int FirstStagePostDetectionSeconds = 10;
    private const int ShutdownRespawnQuietSeconds = 2;
    private const int ComponentReadyTimeoutSeconds = 180;
    private const int FinalLaunchReadyTimeoutSeconds = 240;
    private const int StartupSettleSeconds = 15;
    private const int StableReadySeconds = 8;
    private const int ShutdownTimeoutSeconds = 20;
    private static readonly object LogLock = new object();

    private static string LogDirectory
    {
        get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "내부파일", "로그"); }
    }

    private static string LogFile
    {
        get { return Path.Combine(LogDirectory, "ghub-" + DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".log"); }
    }

    [STAThread]
    private static int Main()
    {
        Mutex mutex = null;
        bool ownsMutex = false;

        try
        {
            TryInitializeLogging();
            mutex = new Mutex(false, MutexName);
            try
            {
                ownsMutex = mutex.WaitOne(0, false);
            }
            catch (AbandonedMutexException)
            {
                // The previous launcher crashed. The mutex is now owned by this process.
                ownsMutex = true;
                Log("이전 실행기가 비정상 종료되어 단독 실행 잠금을 회수했습니다.", "WARN");
            }

            if (!ownsMutex)
            {
                Log("이미 실행 중인 런처가 있어 중복 실행을 종료합니다.", "WARN");
                return 2;
            }

            if (!IsAdministrator())
            {
                ShowError("관리자 권한으로 실행되지 않았습니다.\r\nEXE의 app.manifest가 포함되어 있는지 확인해 주세요.");
                return 1;
            }

            string installDirectory = FindInstallDirectory();
            string mainExe = Path.Combine(installDirectory, "lghub.exe");
            Log("G HUB 설치 경로 확인: " + installDirectory);
            Log("실행 파일 버전: " + SafeFileVersion(mainExe));

            try
            {
                Log("3단계 초기화 절차 시작: 1차 로딩 → 종료 → 2차 구성 요소 확인 → 종료 → 3차 최종 실행");
                WaitForStartupSettle();

                // Begin from a known state. Only verified processes under the detected LGHUB
                // installation directory are eligible for shutdown.
                StopGHubProcesses(installDirectory, ShutdownTimeoutSeconds);

                LaunchAndWaitForFirstStage(installDirectory, 1, FirstStageDetectionTimeoutSeconds, FirstStagePostDetectionSeconds);
                StopGHubProcesses(installDirectory, ShutdownTimeoutSeconds);

                StartAndVerify(installDirectory, ComponentReadyTimeoutSeconds, StableReadySeconds, "2차 구성 요소 확인", true);
                Log("2차 구성 요소 확인 완료. 다음 단계 전 G HUB 전체 종료를 시작합니다.");
                StopGHubProcesses(installDirectory, ShutdownTimeoutSeconds);

                StartAndVerify(installDirectory, FinalLaunchReadyTimeoutSeconds, StableReadySeconds, "3차 최종 실행", true);
                Log("성공: 3차 최종 실행에서 G HUB 본체, Agent, Updater가 모두 안정적으로 확인되었습니다. 3차 이후 종료 작업은 수행하지 않으며 G HUB를 실행 상태로 유지합니다.");
                RecordFinalProcessSnapshot(installDirectory);
                ConfirmMacroFunctionality();
                return 0;
            }
            catch (Exception ex)
            {
                Log("3단계 초기화 절차 실패: " + ex, "FATAL");
                try
                {
                    Log("실패 복구: 설치 경로가 확인되는 G HUB 관련 프로세스만 정리합니다.", "WARN");
                    StopGHubProcesses(installDirectory, ShutdownTimeoutSeconds);
                    Log("실패 복구 종료 확인 완료");
                }
                catch (Exception cleanupError)
                {
                    Log("실패 복구 중 일부 프로세스를 정리하지 못했습니다: " + cleanupError, "ERROR");
                }

                string diagnosis = DiagnoseFailure(ex);
                Log("자동 원인 진단: " + diagnosis, "ERROR");
                string failure = "G HUB 3단계 실행을 완료하지 못했습니다.\r\n\r\n원인 요약: " + diagnosis + "\r\n\r\n" + ex.Message +
                                 "\r\n\r\n로그 위치:\r\n" + LogFile;
                ShowError(failure);
                return 1;
            }
        }
        catch (Exception ex)
        {
            Log("처리되지 않은 오류: " + ex, "FATAL");
            ShowError("G HUB 실행기 오류:\r\n" + ex.Message + "\r\n\r\n로그 위치:\r\n" + LogFile);
            return 1;
        }
        finally
        {
            Log("원클릭 실행기 종료 단계 진입: 추가 백그라운드 작업 없이 메인 프로세스를 종료합니다. G HUB 최종 세션은 유지합니다.");
            if (mutex != null)
            {
                if (ownsMutex)
                {
                    try { mutex.ReleaseMutex(); Log("단독 실행 Mutex 해제 완료"); }
                    catch (Exception ex) { Log("Mutex 해제 경고: " + ex.Message, "WARN"); }
                }
                mutex.Dispose();
                Log("Mutex 핸들 Dispose 완료. 원클릭 실행기 종료.");
            }
            else
            {
                Log("소유한 Mutex가 없어 별도 잠금 해제 없이 종료합니다.");
            }
        }
    }

    private static void WaitForStartupSettle()
    {
        uint uptimeMs = unchecked((uint)Environment.TickCount);
        int settleSeconds = uptimeMs < 120000U ? 30 : (uptimeMs < 600000U ? 20 : StartupSettleSeconds);
        Log("Windows 부팅 경과 기반 초기 안정화: 부팅 후 약 " + (uptimeMs / 1000U) + "초, 대기 " + settleSeconds + "초");
        Thread.Sleep(TimeSpan.FromSeconds(settleSeconds));
    }

    private static string DiagnoseReadinessFailure(string state, bool requireUpdater)
    {
        if (state.IndexOf("G HUB=0", StringComparison.OrdinalIgnoreCase) >= 0) return "G HUB 메인 프로세스 미감지 또는 실행 중 종료";
        if (state.IndexOf("Agent=0", StringComparison.OrdinalIgnoreCase) >= 0) return "G HUB Agent 미감지";
        if (requireUpdater && state.IndexOf("Updater=0", StringComparison.OrdinalIgnoreCase) >= 0) return "G HUB Updater 미감지";
        if (state.IndexOf("경로 확인 대기=0", StringComparison.OrdinalIgnoreCase) < 0) return "프로세스 실행 경로 확인 지연 또는 접근 거부";
        return "필수 구성 요소의 연속 안정성 확인 실패(재시작/교체 가능성)";
    }

    private static string DiagnoseFailure(Exception ex)
    {
        string message = ex == null ? String.Empty : ex.Message;
        if (message.IndexOf("설치 폴더", StringComparison.OrdinalIgnoreCase) >= 0 || message.IndexOf("실행 파일", StringComparison.OrdinalIgnoreCase) >= 0) return "G HUB 설치 경로 또는 실행 파일 확인 실패";
        if (message.IndexOf("Updater", StringComparison.OrdinalIgnoreCase) >= 0) return "G HUB Updater 시작/안정성 확인 실패";
        if (message.IndexOf("Agent", StringComparison.OrdinalIgnoreCase) >= 0) return "G HUB Agent 시작/안정성 확인 실패";
        if (message.IndexOf("종료", StringComparison.OrdinalIgnoreCase) >= 0) return "G HUB 프로세스 종료 또는 종료 후 재생성 확인 실패";
        if (message.IndexOf("시간", StringComparison.OrdinalIgnoreCase) >= 0 || message.IndexOf("Timeout", StringComparison.OrdinalIgnoreCase) >= 0) return "단계별 제한 시간 초과";
        if (message.IndexOf("경로", StringComparison.OrdinalIgnoreCase) >= 0) return "프로세스 실행 경로 검증 실패";
        return "초기화 단계 예외 발생: " + message;
    }

    private static void TryInitializeLogging()
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            PruneOldLogs();
            Log("========== 런처 시작 ==========");
        }
        catch
        {
            // Logging must not prevent a launch attempt. A later error dialog still reports failures.
        }
    }

    private static bool IsAdministrator()
    {
        using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
        {
            WindowsPrincipal principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    private static void ShowError(string message)
    {
        try { MessageBox.Show(message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error); }
        catch { }
    }

    private static void Log(string message, string level)
    {
        string safeMessage = (message ?? String.Empty).Replace("\r", " ").Replace("\n", " ");
        string line = "[" + DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fffZ", CultureInfo.InvariantCulture) +
                      "] [" + level + "] " + safeMessage + Environment.NewLine;
        try
        {
            lock (LogLock)
            {
                Directory.CreateDirectory(LogDirectory);
                FileInfo current = new FileInfo(LogFile);
                if (current.Exists && current.Length > 5L * 1024L * 1024L)
                {
                    string rotated = LogFile + ".old";
                    try { if (File.Exists(rotated)) File.Delete(rotated); current.MoveTo(rotated); }
                    catch { /* Logging remains best-effort. */ }
                }
                using (FileStream stream = new FileStream(LogFile, FileMode.Append, FileAccess.Write, FileShare.Read))
                using (StreamWriter writer = new StreamWriter(stream)) writer.Write(line);
            }
        }
        catch
        {
            // Do not crash the launcher because the log destination is unavailable.
        }
    }

    private static void Log(string message)
    {
        Log(message, "INFO");
    }

    private static void PruneOldLogs()
    {
        try
        {
            DirectoryInfo directory = new DirectoryInfo(LogDirectory);
            if (!directory.Exists) return;

            FileInfo[] files = directory.GetFiles("ghub-*.log");
            Array.Sort(files, delegate(FileInfo a, FileInfo b)
            {
                return b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc);
            });

            for (int i = 14; i < files.Length; i++)
            {
                try { files[i].Delete(); }
                catch (Exception ex) { Log("오래된 로그 정리 실패: " + ex.Message, "WARN"); }
            }
        }
        catch (Exception ex)
        {
            Log("로그 정리 실패: " + ex.Message, "WARN");
        }
    }

    private static string FindInstallDirectory()
    {
        List<string> candidates = new List<string>();
        AddCandidate(candidates, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "LGHUB");
        AddCandidate(candidates, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "LGHUB");
        // Avoid launching an executable from a user-writable profile with an elevated token.
        AddRegistryInstallLocations(candidates, RegistryHive.LocalMachine, RegistryView.Registry64);
        AddRegistryInstallLocations(candidates, RegistryHive.LocalMachine, RegistryView.Registry32);

        HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string candidate in candidates)
        {
            string fullPath;
            try { fullPath = NormalizePath(candidate); }
            catch (Exception ex)
            {
                Log("설치 후보 경로 무시: " + candidate + " (" + ex.Message + ")", "WARN");
                continue;
            }

            if (!seen.Add(fullPath)) continue;

            string exe = Path.Combine(fullPath, "lghub.exe");
            if (File.Exists(exe) && !Directory.Exists(exe))
                return fullPath;
        }

        throw new FileNotFoundException("G HUB 설치 폴더에서 lghub.exe를 찾지 못했습니다. 기본 설치 경로와 설치 상태를 확인해 주세요.");
    }

    private static void AddCandidate(List<string> candidates, string root, string child)
    {
        if (!String.IsNullOrWhiteSpace(root))
            candidates.Add(Path.Combine(root, child));
    }

    private static string NormalizePath(string path)
    {
        if (String.IsNullOrWhiteSpace(path))
            throw new ArgumentException("빈 경로입니다.");
        string expanded = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
        string full = Path.GetFullPath(expanded);
        string root = Path.GetPathRoot(full);
        return String.Equals(full, root, StringComparison.OrdinalIgnoreCase)
            ? full : full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private static bool IsUnderProgramFiles(string path)
    {
        string[] roots = { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) };
        foreach (string root in roots)
        {
            if (String.IsNullOrWhiteSpace(root)) continue;
            string normalized = NormalizePath(root) + Path.DirectorySeparatorChar;
            if (path.StartsWith(normalized, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static void AddRegistryInstallLocations(List<string> candidates, RegistryHive hive, RegistryView view)
    {
        try
        {
            using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
            using (RegistryKey uninstall = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
            {
                if (uninstall == null) return;

                foreach (string subName in uninstall.GetSubKeyNames())
                {
                    try
                    {
                        using (RegistryKey app = uninstall.OpenSubKey(subName))
                        {
                            if (app == null) continue;
                            string displayName = Convert.ToString(app.GetValue("DisplayName"));
                            string location = Convert.ToString(app.GetValue("InstallLocation"));

                            if (!String.IsNullOrWhiteSpace(displayName) &&
                                displayName.IndexOf("Logitech G HUB", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                !String.IsNullOrWhiteSpace(location))
                            {
                                string normalized = NormalizePath(location);
                                if (IsUnderProgramFiles(normalized)) candidates.Add(normalized);
                                else Log("Program Files 외부 레지스트리 경로를 거부했습니다: " + normalized, "WARN");
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Log("레지스트리 설치 정보 읽기 실패: " + ex.Message, "WARN");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log("레지스트리 탐색 실패(" + hive + "/" + view + "): " + ex.Message, "WARN");
        }
    }

    private static string SafeFileVersion(string path)
    {
        try { return FileVersionInfo.GetVersionInfo(path).FileVersion ?? "버전 정보 없음"; }
        catch (Exception ex) { Log("버전 정보 조회 실패: " + ex.Message, "WARN"); return "조회 실패"; }
    }

    private sealed class TargetProcess
    {
        public Process Process;
        public string Name;
        public string Path;
        public int Id;
    }

    private sealed class ProcessScan
    {
        public readonly List<TargetProcess> Matches = new List<TargetProcess>();
        public readonly List<string> Inaccessible = new List<string>();
    }

    private static ProcessScan ScanTargetProcesses(string installDirectory)
    {
        return ScanTargetProcesses(installDirectory, -1, 0L);
    }

    // trustedMainPid/startTicks identify the exact lghub.exe instance started by this launcher.
    // For that one process only, use the executable path we launched instead of immediately
    // querying MainModule.FileName, which can transiently fail with Win32 ERROR_PARTIAL_COPY (299).
    private static ProcessScan ScanTargetProcesses(string installDirectory, int trustedMainPid, long trustedMainStartTicks)
    {
        ProcessScan scan = new ProcessScan();
        string normalizedInstall = NormalizePath(installDirectory);
        string prefix = normalizedInstall + Path.DirectorySeparatorChar;
        foreach (string name in TargetNames)
        {
            Process[] processes;
            try { processes = Process.GetProcessesByName(name); }
            catch (Exception ex) { scan.Inaccessible.Add(name + " 목록 조회 실패: " + ex.Message); continue; }
            foreach (Process process in processes)
            {
                bool retained = false;
                try
                {
                    int processId = process.Id;
                    if (String.Equals(name, "lghub", StringComparison.OrdinalIgnoreCase) &&
                        processId == trustedMainPid && trustedMainStartTicks > 0L)
                    {
                        long actualStartTicks = process.StartTime.ToUniversalTime().Ticks;
                        if (actualStartTicks == trustedMainStartTicks)
                        {
                            scan.Matches.Add(new TargetProcess
                            {
                                Process = process,
                                Name = name,
                                Path = Path.Combine(normalizedInstall, "lghub.exe"),
                                Id = processId
                            });
                            retained = true;
                            continue;
                        }
                    }

                    string imagePath;
                    try { imagePath = ReadProcessImagePath(process); }
                    catch (InvalidOperationException) { continue; }
                    catch (Exception ex) { scan.Inaccessible.Add(name + " PID " + SafePid(process) + " 경로 확인 실패: " + ex.Message); continue; }
                    if (String.IsNullOrWhiteSpace(imagePath))
                    {
                        scan.Inaccessible.Add(name + " PID " + SafePid(process) + " 경로가 비어 있습니다.");
                        continue;
                    }
                    string fullPath = NormalizePath(imagePath);
                    if (String.Equals(fullPath, normalizedInstall, StringComparison.OrdinalIgnoreCase) ||
                        fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        scan.Matches.Add(new TargetProcess { Process = process, Name = name, Path = fullPath, Id = processId });
                        retained = true;
                    }
                }
                catch (InvalidOperationException) { }
                catch (Exception ex) { scan.Inaccessible.Add(name + " PID " + SafePid(process) + " 검사 실패: " + ex.Message); }
                finally { if (!retained) process.Dispose(); }
            }
        }
        return scan;
    }

    private static string ReadProcessImagePath(Process process)
    {
        Win32Exception partialCopy = null;
        for (int attempt = 1; attempt <= 5; attempt++)
        {
            try { return process.MainModule.FileName; }
            catch (Win32Exception ex)
            {
                if (ex.NativeErrorCode != 299) throw;
                partialCopy = ex;
                if (attempt < 5) Thread.Sleep(150);
            }
        }

        throw new IOException(
            "프로세스 모듈 경로 조회가 준비되지 않았습니다(Win32 오류 299, 5회 재시도).", partialCopy);
    }

    private static int SafePid(Process process)
    {
        try { return process.Id; }
        catch { return -1; }
    }

    private static void DisposeScan(ProcessScan scan)
    {
        if (scan == null) return;
        DisposeProcesses(scan.Matches);
    }

    private static void EnsureNoInaccessibleTargets(ProcessScan scan)
    {
        if (scan.Inaccessible.Count == 0) return;

        string details = String.Join(Environment.NewLine, scan.Inaccessible.ToArray());
        Log("일부 대상 프로세스의 경로를 확인할 수 없습니다. 안전을 위해 종료/준비 완료 판정을 중단합니다.\r\n" + details, "ERROR");
        throw new InvalidOperationException("G HUB 관련 프로세스의 실행 경로를 확인할 수 없습니다. 관리자 권한 또는 보안 프로그램의 접근 제한을 확인해 주세요.");
    }

    private static void StopGHubProcesses(string installDirectory, int timeoutSeconds)
    {
        Log("G HUB 종료 시작: Updater → Agent → 메인 순서. 종료 후 재생성 감시 포함");
        Stopwatch total = Stopwatch.StartNew();
        Stopwatch quiet = new Stopwatch();
        Stopwatch inaccessibleLogThrottle = Stopwatch.StartNew();
        string[] shutdownOrder = { "lghub_updater", "lghub_agent", "lghub" };
        while (total.Elapsed < TimeSpan.FromSeconds(timeoutSeconds))
        {
            ProcessScan scan = ScanTargetProcesses(installDirectory);
            try
            {
                if (scan.Matches.Count == 0 && scan.Inaccessible.Count == 0)
                {
                    if (!quiet.IsRunning) quiet.Start();
                    if (quiet.Elapsed >= TimeSpan.FromSeconds(ShutdownRespawnQuietSeconds))
                    {
                        Log("G HUB 종료 및 " + ShutdownRespawnQuietSeconds + "초 재생성 감시 완료. 소요=" +
                            total.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "초");
                        return;
                    }
                }
                else
                {
                    quiet.Reset();
                    foreach (string component in shutdownOrder)
                    {
                        foreach (TargetProcess target in scan.Matches)
                        {
                            if (!String.Equals(target.Name, component, StringComparison.OrdinalIgnoreCase)) continue;
                            try
                            {
                                if (!target.Process.HasExited)
                                {
                                    Log("설치 경로 검증 완료 프로세스 종료: " + target.Name + " PID=" + target.Id);
                                    target.Process.Kill();
                                    if (!target.Process.WaitForExit(2000) && !target.Process.HasExited)
                                        Log("종료 대기 시간 초과, 다음 확인 주기에서 재검사: " + target.Name + " PID=" + target.Id, "WARN");
                                }
                            }
                            catch (InvalidOperationException) { }
                            catch (Exception ex) { Log("프로세스 종료 실패: " + target.Name + " PID=" + target.Id + " - " + ex.Message, "WARN"); }
                        }
                    }
                }
                if (scan.Inaccessible.Count > 0 && inaccessibleLogThrottle.Elapsed >= TimeSpan.FromSeconds(5))
                {
                    Log("실행 경로 미확인 G HUB 프로세스 " + scan.Inaccessible.Count +
                        "개. 안전을 위해 종료하지 않고 재확인합니다.", "WARN");
                    inaccessibleLogThrottle.Restart();
                }
            }
            finally { DisposeScan(scan); }
            Thread.Sleep(350);
        }
        ProcessScan finalScan = ScanTargetProcesses(installDirectory);
        try
        {
            string details = finalScan.Inaccessible.Count == 0 ? "경로 미확인 프로세스 없음" :
                String.Join(Environment.NewLine, finalScan.Inaccessible.ToArray());
            string remaining = finalScan.Matches.Count == 0 ? "없음" :
                String.Join(", ", finalScan.Matches.ConvertAll(delegate(TargetProcess p) { return p.Name + "(PID " + p.Id + ")"; }).ToArray());
            throw new TimeoutException("제한 시간 " + timeoutSeconds +
                "초 안에 G HUB 종료 및 재생성 감시를 완료하지 못했습니다. 남은 프로세스=" +
                remaining + ", 경로 미확인=" + finalScan.Inaccessible.Count + ". " + details);
        }
        finally { DisposeScan(finalScan); }
    }

    private static void LaunchAndWaitForFirstStage(string installDirectory, int stageNumber, int detectionTimeoutSeconds, int postDetectionSeconds)
    {
        string exe = Path.Combine(installDirectory, "lghub.exe");
        if (!File.Exists(exe) || Directory.Exists(exe)) throw new FileNotFoundException("G HUB 실행 파일이 없습니다.", exe);
        if (!IsUnderProgramFiles(installDirectory)) throw new System.Security.SecurityException("관리자 권한 실행은 Program Files 설치 경로만 허용합니다.");
        Stopwatch stageTimer = Stopwatch.StartNew();
        Log(stageNumber + "차 실행: G HUB 메인 프로세스 즉시 감시 시작. 감지 제한=" + detectionTimeoutSeconds + "초");
        Process started = Process.Start(new ProcessStartInfo { FileName = exe, WorkingDirectory = installDirectory, UseShellExecute = false, CreateNoWindow = true });
        if (started == null) throw new InvalidOperationException("Windows가 1차 G HUB 실행 요청을 수락하지 않았습니다.");
        try { Log(stageNumber + "차 실행 요청 접수: PID=" + started.Id); } finally { started.Dispose(); }
        Stopwatch detection = Stopwatch.StartNew();
        bool detected = false;
        while (detection.Elapsed < TimeSpan.FromSeconds(detectionTimeoutSeconds))
        {
            ProcessScan scan = ScanTargetProcesses(installDirectory);
            try
            {
                EnsureNoInaccessibleTargets(scan);
                int mainCount = CountTargets(scan.Matches, "lghub");
                if (mainCount > 0)
                {
                    Log("1차 G HUB 메인 프로세스 감지: " + mainCount + "개. 감지 소요=" +
                        detection.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "초");
                    detected = true; break;
                }
            }
            finally { DisposeScan(scan); }
            Thread.Sleep(250);
        }
        if (!detected) throw new TimeoutException("1차 확인 실패: " + detectionTimeoutSeconds + "초 안에 G HUB 메인 프로세스(lghub)를 감지하지 못했습니다.");
        Stopwatch hold = Stopwatch.StartNew();
        while (hold.Elapsed < TimeSpan.FromSeconds(postDetectionSeconds))
        {
            ProcessScan scan = ScanTargetProcesses(installDirectory);
            try
            {
                EnsureNoInaccessibleTargets(scan);
                if (CountTargets(scan.Matches, "lghub") == 0)
                    throw new InvalidOperationException("1차 확인 실패: 메인 프로세스 감지 후 " + postDetectionSeconds + "초 대기 중 G HUB가 사라졌습니다.");
            }
            finally { DisposeScan(scan); }
            Thread.Sleep(250);
        }
        ProcessScan finalScan = ScanTargetProcesses(installDirectory);
        try
        {
            EnsureNoInaccessibleTargets(finalScan);
            Log("1차 확인 완료: 메인=" + CountTargets(finalScan.Matches, "lghub") +
                ", Agent=" + CountTargets(finalScan.Matches, "lghub_agent") +
                ", Updater=" + CountTargets(finalScan.Matches, "lghub_updater") +
                ". 메인 감지 후 " + postDetectionSeconds + "초 대기 완료. 전체 종료 단계로 진행합니다.");
        }
        finally { DisposeScan(finalScan); }
        Log("1차 단계 총 소요=" + stageTimer.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "초");
    }

    private static int CountTargets(List<TargetProcess> processes, string name)
    {
        int count = 0;
        foreach (TargetProcess target in processes)
            if (String.Equals(target.Name, name, StringComparison.OrdinalIgnoreCase)) count++;
        return count;
    }

    private static void StartAndVerify(string installDirectory, int timeoutSeconds, int stableSeconds, string stageName, bool requireUpdater)
    {
        string exe = Path.Combine(installDirectory, "lghub.exe");
        if (!File.Exists(exe) || Directory.Exists(exe))
            throw new FileNotFoundException("G HUB 실행 파일이 없습니다.", exe);
        if (!IsUnderProgramFiles(installDirectory))
            throw new System.Security.SecurityException("관리자 권한 실행은 Program Files 설치 경로만 허용합니다.");

        Log(stageName + " - G HUB 실행 요청");
        Process started = Process.Start(new ProcessStartInfo
        {
            FileName = exe,
            WorkingDirectory = installDirectory,
            UseShellExecute = false,
            CreateNoWindow = true
        });

        if (started == null)
            throw new InvalidOperationException("Windows가 G HUB 실행 요청을 수락하지 않았습니다.");

        try
        {
            int startedPid = started.Id;
            long startedStartTicks;
            try { startedStartTicks = started.StartTime.ToUniversalTime().Ticks; }
            catch (Exception ex)
            {
                throw new InvalidOperationException("실행한 G HUB 프로세스의 시작 시각을 확인하지 못했습니다.", ex);
            }

            Log(stageName + " - 실행 요청 PID: " + startedPid + " (시작 시각 식별값 확보)");

            Stopwatch total = Stopwatch.StartNew();
            Stopwatch stable = new Stopwatch();
            string stableIdentity = null;
            Stopwatch inaccessibleLogThrottle = Stopwatch.StartNew();
            Stopwatch statusLogThrottle = Stopwatch.StartNew();
            string lastState = "아직 프로세스 상태를 수집하지 못했습니다.";

            while (total.Elapsed < TimeSpan.FromSeconds(timeoutSeconds))
            {
                ProcessScan scan = ScanTargetProcesses(installDirectory, startedPid, startedStartTicks);
                bool ready = false;
                try
                {
                    int mainCount = CountTargets(scan.Matches, "lghub");
                    int agentCount = CountTargets(scan.Matches, "lghub_agent");
                    int updaterCount = CountTargets(scan.Matches, "lghub_updater");
                    lastState = "G HUB=" + mainCount + ", Agent=" + agentCount +
                        ", Updater=" + updaterCount + ", 경로 확인 대기=" + scan.Inaccessible.Count;

                    // Readiness polling is observational only. Unknown paths are never terminated
                    // or accepted as ready; transient metadata failures reset the stability timer.
                    if (scan.Inaccessible.Count > 0 && inaccessibleLogThrottle.Elapsed >= TimeSpan.FromSeconds(10))
                    {
                        Log(stageName + " - 경로를 아직 확인할 수 없는 대상 " + scan.Inaccessible.Count +
                            "개. 종료하지 않고 다음 확인 주기에 재검사합니다.", "WARN");
                        inaccessibleLogThrottle.Restart();
                    }

                    if (scan.Inaccessible.Count > 0)
                    {
                        stableIdentity = null;
                        stable.Reset();
                    }

                    bool componentsPresent = scan.Inaccessible.Count == 0 &&
                        mainCount > 0 && agentCount > 0 && (!requireUpdater || updaterCount > 0);

                    if (componentsPresent)
                    {
                        string identity;
                        try
                        {
                            // Include every matching instance, not just the first one. A restart,
                            // replacement, or extra component instance resets the stability window.
                            identity = ComponentIdentity(scan.Matches, "lghub") + "|" +
                                ComponentIdentity(scan.Matches, "lghub_agent") +
                                (requireUpdater ? "|" + ComponentIdentity(scan.Matches, "lghub_updater") : String.Empty);
                        }
                        catch (Exception identityError)
                        {
                            Log(stageName + " - 프로세스 시작 정보가 아직 준비되지 않아 재확인합니다: " + identityError.Message, "WARN");
                            stableIdentity = null;
                            stable.Reset();
                            identity = null;
                        }

                        if (identity != null)
                        {
                            if (!String.Equals(identity, stableIdentity, StringComparison.Ordinal))
                            {
                                stableIdentity = identity;
                                stable.Reset();
                                stable.Start();
                                Log(stageName + " - G HUB/Agent" + (requireUpdater ? "/Updater" : String.Empty) +
                                    " 전체 인스턴스 확인. 안정성 측정 시작 (" + lastState + "; " + identity + ")");
                            }

                            if (stable.Elapsed >= TimeSpan.FromSeconds(stableSeconds))
                            {
                                Log(stageName + " 준비 확인: " + lastState +
                                    (requireUpdater ? " (세 구성 요소 필수 조건 충족)" : " (Updater 선택 조건)") +
                                    ". 소요=" + total.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) +
                                    "초. 단, Lua 매크로 로드/작동 자체는 별도 검증이 필요합니다.");
                                ready = true;
                            }
                        }
                    }
                    else
                    {
                        stableIdentity = null;
                        stable.Reset();
                    }

                    if (!ready && statusLogThrottle.Elapsed >= TimeSpan.FromSeconds(10))
                    {
                        Log(stageName + " 진행 상태: " + lastState +
                            ", 안정성 측정=" + (stable.IsRunning ? stable.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "초" : "대기"));
                        statusLogThrottle.Restart();
                    }
                }
                finally
                {
                    DisposeScan(scan);
                }

                if (ready) return;
                Thread.Sleep(500);
            }

            Log(stageName + " 시간 초과 직전 최종 상태: " + lastState, "ERROR");
            throw new TimeoutException(stageName + ": 제한 시간 " + timeoutSeconds +
                "초 안에 G HUB 본체, Agent" + (requireUpdater ? ", Updater" : String.Empty) +
                "가 모두 " + stableSeconds + "초 이상 안정적으로 유지되지 않았습니다. 실패 원인: " +
                DiagnoseReadinessFailure(lastState, requireUpdater) + ". 마지막 상태: " + lastState);
        }
        finally
        {
            started.Dispose();
        }
    }


    // Process readiness is not proof that a user profile or Lua macro is loaded.
    // Ask the user to perform a real, harmless test and record only their confirmation.
    private static void ConfirmMacroFunctionality()
    {
        string prompt =
            "G HUB 3단계 실행과 본체/Agent/Updater 안정성 확인이 완료되었습니다.\r\n\r\n" +
            "이제 실제 매크로 작동을 확인해 주세요.\r\n" +
            "1. G HUB에서 사용할 프로필이 선택되어 있는지 확인합니다.\r\n" +
            "2. 평소 사용하는 매크로 버튼을 한 번 눌러 예상 동작을 확인합니다.\r\n\r\n" +
            "[예] 매크로가 정상 작동함\r\n" +
            "[아니요] 매크로가 작동하지 않음\r\n" +
            "[취소] 지금은 테스트하지 않음\r\n\r\n" +
            "주의: 이 확인은 사용자의 테스트 결과를 기록하는 것이며, 런처가 Lua 내부 상태나 입력을 자동 판독하는 기능은 아닙니다.";

        try
        {
            DialogResult result = MessageBox.Show(prompt, AppTitle + " - 매크로 확인",
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (result == DialogResult.Yes)
            {
                Log("사용자 확인: 실제 매크로 버튼 테스트 정상 작동");
                MessageBox.Show("사용자 테스트 결과를 정상으로 기록했습니다.\r\nG HUB는 계속 실행 상태로 유지됩니다.",
                    AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else if (result == DialogResult.No)
            {
                Log("사용자 확인: 실제 매크로 버튼 테스트 실패");
                MessageBox.Show(
                    "매크로 작동 실패로 기록했습니다.\r\n\r\n" +
                    "확인할 항목:\r\n" +
                    "- G HUB에서 올바른 프로필이 활성화되어 있는지\r\n" +
                    "- 매크로가 해당 프로필/버튼에 할당되어 있는지\r\n" +
                    "- Lua 스크립트 오류가 G HUB에 표시되는지\r\n" +
                    "- 장치가 G HUB에서 정상 인식되는지\r\n\r\n" +
                    "상세 기록: " + LogFile,
                    AppTitle + " - 매크로 확인", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            else
            {
                Log("사용자 확인: 실제 매크로 테스트 보류/건너뜀");
            }
        }
        catch (Exception ex)
        {
            Log("매크로 확인 대화상자 표시 실패: " + ex.Message, "WARN");
        }
    }

    private static void RecordFinalProcessSnapshot(string installDirectory)
    {
        ProcessScan scan = null;
        try
        {
            scan = ScanTargetProcesses(installDirectory);
            EnsureNoInaccessibleTargets(scan);
            Log("최종 프로세스 스냅샷 시작: 대상 " + scan.Matches.Count + "개");
            foreach (TargetProcess target in scan.Matches)
            {
                string started;
                try { started = target.Process.StartTime.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture); }
                catch { started = "조회 불가"; }
                Log("최종 프로세스: " + target.Name + " PID=" + target.Id + " 시작=" + started + " 경로=" + target.Path);
            }
            Log("최종 프로세스 스냅샷 종료");
        }
        catch (Exception ex)
        {
            // Diagnostics are best-effort and must not shut down a healthy final G HUB session.
            Log("최종 프로세스 스냅샷을 완전히 기록하지 못했습니다: " + ex.Message, "WARN");
        }
        finally
        {
            DisposeScan(scan);
        }
    }

    private static string ProcessIdentity(Process process)
    {
        try { return process.Id.ToString(CultureInfo.InvariantCulture) + "@" + process.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture); }
        catch (Exception ex) { throw new InvalidOperationException("프로세스 시작 시각 확인 실패", ex); }
    }

    private static string ComponentIdentity(List<TargetProcess> processes, string name)
    {
        List<string> identities = new List<string>();
        foreach (TargetProcess target in processes)
        {
            if (String.Equals(target.Name, name, StringComparison.OrdinalIgnoreCase))
                identities.Add(ProcessIdentity(target.Process));
        }
        identities.Sort(StringComparer.Ordinal);
        return String.Join(",", identities.ToArray());
    }

    private static void DisposeProcesses(List<TargetProcess> processes)
    {
        foreach (TargetProcess target in processes)
        {
            try { target.Process.Dispose(); }
            catch { }
        }
    }
}
