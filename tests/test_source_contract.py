from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / "내부파일" / "GHubOneClick.cs"
PACKAGE = ROOT / "package.ps1"
BUILD = ROOT / "build.ps1"
WORKFLOW = ROOT / ".github" / "workflows" / "ci.yml"


class SourceContractTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.code = SOURCE.read_text(encoding="utf-8-sig")
        cls.package = PACKAGE.read_text(encoding="utf-8-sig")
        cls.build = BUILD.read_text(encoding="utf-8-sig")
        cls.workflow = WORKFLOW.read_text(encoding="utf-8-sig")

    def section(self, start_marker, end_marker):
        start = self.code.index(start_marker)
        end = self.code.index(end_marker, start)
        return self.code[start:end]

    def test_only_expected_ghub_process_names_are_targets(self):
        self.assertIn('"lghub", "lghub_agent", "lghub_updater"', self.code)
        self.assertNotIn('"MapleStory"', self.code)
        self.assertNotIn('"MapleStory.exe"', self.code)

    def test_process_shutdown_requires_verified_install_path_and_rechecks(self):
        body = self.section("private static void StopGHubProcesses", "private static void LaunchAndWaitForFirstStage")
        self.assertIn("while (total.Elapsed < TimeSpan.FromSeconds(timeoutSeconds))", body)
        self.assertIn("ScanTargetProcesses(installDirectory)", body)
        self.assertIn("target.Process.Kill()", body)
        self.assertIn("scan.Inaccessible.Count", body)
        self.assertIn("설치 경로 검증 완료 프로세스 종료", body)
        self.assertIn("재확인합니다", body)

    def test_unknown_process_paths_are_never_accepted_as_ready(self):
        body = self.section("private static void StartAndVerify", "private static void ConfirmMacroFunctionality")
        self.assertIn("scan.Inaccessible.Count > 0", body)
        self.assertIn("scan.Inaccessible.Count == 0", body)
        self.assertIn("componentsPresent", body)

    def test_second_and_third_stages_require_all_three_components(self):
        self.assertIn('"2차 구성 요소 확인", true)', self.code)
        self.assertIn('"3차 최종 실행", true)', self.code)
        body = self.section("private static void StartAndVerify", "private static void ConfirmMacroFunctionality")
        self.assertIn('CountTargets(scan.Matches, "lghub")', body)
        self.assertIn('CountTargets(scan.Matches, "lghub_agent")', body)
        self.assertIn('CountTargets(scan.Matches, "lghub_updater")', body)
        self.assertIn("mainCount > 0 && agentCount > 0 && (!requireUpdater || updaterCount > 0)", body)

    def test_stability_identity_tracks_every_matching_process_instance(self):
        helper = self.section("private static string ComponentIdentity", "private static void DisposeProcesses")
        self.assertIn("foreach (TargetProcess target in processes)", helper)
        self.assertIn("identities.Add(ProcessIdentity(target.Process))", helper)
        self.assertIn("identities.Sort(StringComparer.Ordinal)", helper)
        body = self.section("private static void StartAndVerify", "private static void ConfirmMacroFunctionality")
        self.assertIn('ComponentIdentity(scan.Matches, "lghub")', body)
        self.assertIn('ComponentIdentity(scan.Matches, "lghub_agent")', body)
        self.assertIn('ComponentIdentity(scan.Matches, "lghub_updater")', body)

    def test_readiness_timeout_has_live_diagnostics(self):
        body = self.section("private static void StartAndVerify", "private static void ConfirmMacroFunctionality")
        self.assertIn("statusLogThrottle", body)
        self.assertIn("lastState", body)
        self.assertIn("진행 상태", body)
        self.assertIn("시간 초과 직전 최종 상태", body)

    def test_first_stage_requires_only_main_process(self):
        body = self.section("private static void LaunchAndWaitForFirstStage", "private static int CountTargets")
        self.assertIn('CountTargets(scan.Matches, "lghub")', body)
        self.assertIn('if (CountTargets(scan.Matches, "lghub") == 0)', body)
        self.assertNotIn("if (agentCount == 0)", body)
        self.assertNotIn("if (updaterCount == 0)", body)

    def test_first_stage_detects_main_immediately_then_waits_ten_seconds(self):
        body = self.section("private static void LaunchAndWaitForFirstStage", "private static int CountTargets")
        self.assertIn("while (detection.Elapsed < TimeSpan.FromSeconds(detectionTimeoutSeconds))", body)
        self.assertIn("Thread.Sleep(250)", body)
        self.assertIn("postDetectionSeconds", body)
        self.assertIn("메인 감지 후", body)

    def test_shutdown_order_is_updater_agent_main_and_respawn_is_observed(self):
        body = self.section("private static void StopGHubProcesses", "private static void LaunchAndWaitForFirstStage")
        self.assertIn('{ "lghub_updater", "lghub_agent", "lghub" }', body)
        self.assertIn("ShutdownRespawnQuietSeconds", body)
        self.assertIn("quiet.Elapsed", body)

    def test_failure_diagnosis_and_stage_timing_are_present(self):
        self.assertIn("DiagnoseFailure(ex)", self.code)
        self.assertIn("DiagnoseReadinessFailure(lastState, requireUpdater)", self.code)
        self.assertIn("소요=", self.code)

    def test_third_stage_does_not_shutdown_ghub_after_success(self):
        start = self.code.index('StartAndVerify(installDirectory, FinalLaunchReadyTimeoutSeconds,')
        end = self.code.index('ConfirmMacroFunctionality();', start)
        success_path = self.code[start:end]
        self.assertNotIn("StopGHubProcesses(", success_path)
        self.assertIn("3차 이후 종료 작업은 수행하지 않으며 G HUB를 실행 상태로 유지합니다.", success_path)

    def test_failure_path_attempts_safe_cleanup(self):
        body = self.section("catch (Exception ex)", "string failure =")
        self.assertIn("StopGHubProcesses(installDirectory, ShutdownTimeoutSeconds)", body)
        self.assertIn("실패 복구 종료 확인 완료", body)

    def test_boot_race_mitigation_is_configured(self):
        self.assertIn("StartupSettleSeconds = 15", self.code)
        self.assertIn("uptimeMs < 120000U ? 30 : (uptimeMs < 600000U ? 20 : StartupSettleSeconds)", self.code)
        self.assertIn("FirstStagePostDetectionSeconds = 10", self.code)
        self.assertIn("ComponentReadyTimeoutSeconds = 180", self.code)
        self.assertIn("FinalLaunchReadyTimeoutSeconds = 240", self.code)
        self.assertIn("StableReadySeconds = 8", self.code)

    def test_single_instance_and_elevation_guards_exist(self):
        self.assertIn("new Mutex(false, MutexName)", self.code)
        self.assertIn("mutex.WaitOne(0, false)", self.code)
        self.assertIn("if (!IsAdministrator())", self.code)
        self.assertIn("WindowsBuiltInRole.Administrator", self.code)

    def test_game_process_memory_and_input_are_not_manipulated(self):
        forbidden = [
            "OpenProcess", "ReadProcessMemory", "WriteProcessMemory",
            "SetWindowsHookEx", "SendInput", "keybd_event", "mouse_event"
        ]
        for symbol in forbidden:
            self.assertNotIn(symbol, self.code)

    def test_logging_is_best_effort_and_limited(self):
        self.assertIn("private static void TryInitializeLogging()", self.code)
        self.assertIn("for (int i = 14; i < files.Length; i++)", self.code)
        self.assertIn("5L * 1024L * 1024L", self.code)
        self.assertIn("catch\n        {\n            // Do not crash the launcher because the log destination is unavailable.", self.code)

    def test_logs_are_stored_inside_release_folder_and_launcher_releases_mutex(self):
        self.assertIn('Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "내부파일", "로그")', self.code)
        self.assertNotIn("SpecialFolder.LocalApplicationData", self.code)
        self.assertIn("원클릭 실행기 종료 단계 진입", self.code)
        self.assertIn("mutex.ReleaseMutex()", self.code)
        self.assertIn("mutex.Dispose()", self.code)
        self.assertIn("Mutex 핸들 Dispose 완료", self.code)

    def test_build_uses_only_canonical_source_not_recursive_search(self):
        self.assertIn("내부파일\\GHubOneClick.cs", self.build)
        self.assertIn("내부파일\\app.manifest", self.build)
        self.assertNotIn("Get-ChildItem", self.build)
        self.assertIn("& $packageScript", self.build)

    def test_release_package_has_single_root_and_internal_developer_materials(self):
        self.assertIn("$folderName = 'G HUB 원클릭 실행기'", self.package)
        self.assertIn("($folderName + '.exe')", self.package)
        self.assertIn("'내부파일'", self.package)
        self.assertIn("'_개발자료'", self.package)
        for folder in ("'소스코드'", "'인수인계'", "'검토기록'", "'테스트'"):
            self.assertIn(folder, self.package)
        self.assertIn("CreateFromDirectory($dist, $zipTemp)", self.package)
        self.assertIn("$entry.StartsWith($expectedPrefix", self.package)
        self.assertIn("내부파일/사용방법.txt", self.package)

    def test_ci_publishes_only_the_verified_release_zip(self):
        self.assertIn("dist/G HUB 원클릭 실행기.zip", self.workflow)
        self.assertIn("GHubOneClick-release-package", self.workflow)
        self.assertIn("Upload user release package", self.workflow)
        self.assertNotIn("path: 원클릭/GHubOneClick.exe", self.workflow)


if __name__ == "__main__":
    unittest.main(verbosity=2)
