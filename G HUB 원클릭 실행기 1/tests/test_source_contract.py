from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / "내부파일" / "GHubOneClick.cs"


class SourceContractTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.code = SOURCE.read_text(encoding="utf-8-sig")

    def method(self, name, next_name=None):
        start = self.code.index("private static ", self.code.index(name) - 40)
        if next_name:
            end = self.code.index(next_name, start)
            return self.code[start:end]
        return self.code[start:]

    def test_only_expected_ghub_process_names_are_targets(self):
        self.assertIn('"lghub", "lghub_agent", "lghub_updater"', self.code)
        self.assertNotIn('"MapleStory"', self.code)
        self.assertNotIn('"MapleStory.exe"', self.code)

    def test_process_shutdown_requires_verified_install_path(self):
        start = self.code.index("private static void StopGHubProcesses")
        end = self.code.index("private static void LaunchAndWaitForWarmup", start)
        body = self.code[start:end]
        self.assertIn("while (total.Elapsed < TimeSpan.FromSeconds(timeoutSeconds))", body)
        self.assertIn("ScanTargetProcesses(installDirectory)", body)
        self.assertIn("target.Process.Kill()", body)
        self.assertIn("scan.Inaccessible.Count", body)
        self.assertIn("설치 경로 검증 완료된 G HUB 프로세스 종료", body)
        self.assertIn("재확인합니다", body)

    def test_unknown_process_paths_are_never_accepted_as_ready(self):
        start = self.code.index("private static void StartAndVerify")
        end = self.code.index("private static void ConfirmMacroFunctionality", start)
        body = self.code[start:end]
        self.assertIn("if (scan.Inaccessible.Count > 0)", body)
        self.assertIn('scan.Inaccessible.Count == 0 ? FindFirst(scan.Matches, "lghub") : null', body)

    def test_readiness_requires_main_and_agent_stability(self):
        start = self.code.index("private static void StartAndVerify")
        end = self.code.index("private static TargetProcess FindFirst", start)
        body = self.code[start:end]
        self.assertIn('FindFirst(scan.Matches, "lghub")', body)
        self.assertIn('FindFirst(scan.Matches, "lghub_agent")', body)
        self.assertIn("stable.Elapsed >= TimeSpan.FromSeconds(stableSeconds)", body)

    def test_boot_race_mitigation_is_configured(self):
        self.assertIn("StartupSettleSeconds = 15", self.code)
        self.assertIn("ComponentReadyTimeoutSeconds = 180", self.code)
        self.assertIn("FinalLaunchReadyTimeoutSeconds = 240", self.code)
        self.assertIn("StableReadySeconds = 8", self.code)

    def test_game_process_memory_and_input_are_not_manipulated(self):
        forbidden = ["OpenProcess", "ReadProcessMemory", "WriteProcessMemory", "SetWindowsHookEx", "SendInput", "keybd_event", "mouse_event"]
        for symbol in forbidden:
            self.assertNotIn(symbol, self.code)

    def test_logging_is_best_effort_and_limited(self):
        self.assertIn("private static void TryInitializeLogging()", self.code)
        self.assertIn("for (int i = 14; i < files.Length; i++)", self.code)
        self.assertIn("5L * 1024L * 1024L", self.code)


if __name__ == "__main__":
    unittest.main(verbosity=2)
