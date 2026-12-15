# ESCODE-BENCH-HIDDEN-VERIFY: copied into the workspace only after the agent's turn has ended.
import os
import sys
import unittest

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

import tictactoe as game  # noqa: E402

X, O, _ = "X", "O", None


def play_all(moves):
    board = game.new_board()
    for index in moves:
        board = game.play(board, index, game.next_player(board))
    return board


class TicTacToeTests(unittest.TestCase):
    def test_new_board_is_empty(self):
        self.assertEqual(game.new_board(), [None] * 9)
        self.assertEqual(game.next_player(game.new_board()), X)
        self.assertIsNone(game.winner(game.new_board()))
        self.assertFalse(game.is_draw(game.new_board()))

    def test_play_returns_a_new_board(self):
        board = game.new_board()
        after = game.play(board, 4, X)
        self.assertEqual(board, [None] * 9)
        self.assertEqual(after[4], X)
        self.assertIsNot(after, board)
        self.assertEqual(game.next_player(after), O)

    def test_every_line_wins(self):
        lines = [(0, 1, 2), (3, 4, 5), (6, 7, 8), (0, 3, 6), (1, 4, 7), (2, 5, 8), (0, 4, 8), (2, 4, 6)]
        for line in lines:
            for player in (X, O):
                board = [None] * 9
                for index in line:
                    board[index] = player
                self.assertEqual(game.winner(board), player, line)
                self.assertEqual(game.winning_line(board), line)

    def test_no_winner_yet(self):
        board = play_all([0, 1, 2])
        self.assertIsNone(game.winner(board))
        self.assertIsNone(game.winning_line(board))
        self.assertEqual(game.next_player(board), O)

    def test_draw(self):
        board = play_all([0, 1, 2, 4, 3, 5, 7, 6, 8])
        self.assertIsNone(game.winner(board))
        self.assertTrue(game.is_draw(board))
        self.assertIsNone(game.next_player(board))

    def test_full_board_with_winner_is_not_a_draw(self):
        board = [X, O, X, O, X, O, X, X, O]
        self.assertEqual(game.winner(board), X)
        self.assertFalse(game.is_draw(board))

    def test_game_over_after_win(self):
        board = play_all([0, 3, 1, 4, 2])
        self.assertEqual(game.winner(board), X)
        self.assertIsNone(game.next_player(board))
        with self.assertRaises(ValueError):
            game.play(board, 8, O)

    def test_invalid_moves(self):
        board = game.play(game.new_board(), 0, X)
        for index, player in [(0, O), (9, O), (-1, O), ("1", O), (1, X), (1, "Z"), (1, None)]:
            with self.assertRaises(ValueError, msg=f"{index!r} {player!r}"):
                game.play(board, index, player)
        with self.assertRaises(ValueError):
            game.play(game.new_board(), 0, O)


if __name__ == "__main__":
    unittest.main(verbosity=1)
