import sys


class InvalidExpression(Exception):
    pass


class Parser:
    def __init__(self, text):
        self.text = text
        self.pos = 0

    def peek(self):
        while self.pos < len(self.text) and self.text[self.pos] == " ":
            self.pos += 1
        return self.text[self.pos] if self.pos < len(self.text) else ""

    def take(self):
        char = self.peek()
        self.pos += 1
        return char

    def parse(self):
        value = self.expression()
        if self.peek() != "":
            raise InvalidExpression()
        return value

    def expression(self):
        value = self.term()
        while self.peek() in ("+", "-"):
            if self.take() == "+":
                value += self.term()
            else:
                value -= self.term()
        return value

    def term(self):
        value = self.factor()
        while self.peek() in ("*", "/"):
            if self.take() == "*":
                value *= self.factor()
            else:
                divisor = self.factor()
                if divisor == 0:
                    raise ZeroDivisionError()
                value /= divisor
        return value

    def factor(self):
        char = self.peek()
        if char == "-":
            self.take()
            return -self.factor()
        if char == "(":
            self.take()
            value = self.expression()
            if self.take() != ")":
                raise InvalidExpression()
            return value
        return self.number()

    def number(self):
        self.peek()
        start = self.pos
        while self.pos < len(self.text) and (self.text[self.pos].isdigit() or self.text[self.pos] == "."):
            self.pos += 1
        literal = self.text[start:self.pos]
        if not literal or literal.count(".") > 1 or literal == ".":
            raise InvalidExpression()
        return float(literal)


def format_number(value):
    rounded = round(value, 6)
    if rounded == int(rounded):
        return str(int(rounded))
    return f"{rounded:.6f}".rstrip("0").rstrip(".")


def main(argv):
    expression = " ".join(argv)
    try:
        print(format_number(Parser(expression).parse()))
        return 0
    except ZeroDivisionError:
        print("error: division by zero", file=sys.stderr)
    except InvalidExpression:
        print("error: invalid expression", file=sys.stderr)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
