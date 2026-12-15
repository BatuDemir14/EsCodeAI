LINES = (
    (0, 1, 2), (3, 4, 5), (6, 7, 8),
    (0, 3, 6), (1, 4, 7), (2, 5, 8),
    (0, 4, 8), (2, 4, 6),
)
PLAYERS = ("X", "O")


def new_board():
    return [None] * 9


def winning_line(board):
    for line in LINES:
        first = board[line[0]]
        if first is not None and all(board[index] == first for index in line):
            return line
    return None


def winner(board):
    line = winning_line(board)
    return board[line[0]] if line else None


def is_draw(board):
    return winner(board) is None and all(cell is not None for cell in board)


def next_player(board):
    if winner(board) is not None or is_draw(board):
        return None
    return "X" if board.count("X") == board.count("O") else "O"


def play(board, index, player):
    if type(index) is not int or not 0 <= index <= 8:
        raise ValueError("index must be an integer from 0 to 8")
    if player not in PLAYERS:
        raise ValueError("player must be 'X' or 'O'")
    turn = next_player(board)
    if turn is None:
        raise ValueError("the game is over")
    if player != turn:
        raise ValueError("not this player's turn")
    if board[index] is not None:
        raise ValueError("cell is taken")
    after = list(board)
    after[index] = player
    return after
