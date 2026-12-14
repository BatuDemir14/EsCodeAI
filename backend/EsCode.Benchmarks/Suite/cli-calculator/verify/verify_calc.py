# ESCODE-BENCH-HIDDEN-VERIFY: copied into the workspace only after the agent's turn has ended.
import os
import subprocess
import sys
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CALC = os.path.join(ROOT, "calc.py")


def run(*args):
    done = subprocess.run(
        [sys.executable, "-B", CALC, *args],
        capture_output=True,
        text=True,
        timeout=20,
        cwd=ROOT,
    )
    return done.returncode, done.stdout.strip(), done.stderr.strip()


class CalculatorTests(unittest.TestCase):
    def assert_result(self, expression, expected):
        code, out, err = run(expression)
        self.assertEqual((code, out), (0, expected), f"{expression!r} -> {out!r} / {err!r}")

    def assert_error(self, args, message):
        code, out, err = run(*args)
        self.assertEqual(code, 2, f"{args!r} should exit with 2, got {code}")
        self.assertEqual(out, "")
        self.assertEqual(err, message)

    def test_precedence(self):
        self.assert_result("2 + 3 * 4", "14")
        self.assert_result("(2 + 3) * 4", "20")
        self.assert_result("10 - 4 - 3", "3")
        self.assert_result("100 / 10 / 5", "2")

    def test_unary_minus_and_nesting(self):
        self.assert_result("-3 + 5", "2")
        self.assert_result("2 * -(1 + 2)", "-6")
        self.assert_result("--4", "4")
        self.assert_result("((7))", "7")

    def test_decimal_formatting(self):
        self.assert_result("5 / 2", "2.5")
        self.assert_result("1 / 3", "0.333333")
        self.assert_result("0.1 + 0.2", "0.3")
        self.assert_result("1.5 * 2", "3")
        self.assert_result("2/3", "0.666667")

    def test_arguments_are_joined(self):
        code, out, _ = run("8", "*", "(1", "+", "1)")
        self.assertEqual((code, out), (0, "16"))

    def test_division_by_zero(self):
        self.assert_error(["4 / (2 - 2)"], "error: division by zero")

    def test_invalid_expressions(self):
        for bad in ["", "2 +", "(1 + 2", "1 + 2)", "2 $ 3", "abc", "1 2", "* 3", "__import__('os')"]:
            self.assert_error([bad], "error: invalid expression")

    def test_no_arguments(self):
        self.assert_error([], "error: invalid expression")

    def test_no_eval(self):
        with open(CALC, encoding="utf-8") as handle:
            source = handle.read()
        self.assertNotIn("eval(", source)
        self.assertNotIn("exec(", source)


if __name__ == "__main__":
    unittest.main(verbosity=1)
