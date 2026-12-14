# ESCODE-BENCH-HIDDEN-VERIFY: copied into the workspace only after the agent's turn has ended.
import os
import sys
import unittest

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from inventory import Inventory  # noqa: E402


def stocked():
    book = Inventory()
    book.add("pear", 4, 250)
    book.add("apple", 10, 120)
    book.add("fig", 1, 900)
    return book


class InventoryTests(unittest.TestCase):
    def test_add_accumulates_and_updates_price(self):
        book = stocked()
        book.add("apple", 5, 130)
        self.assertEqual(book.quantity("apple"), 15)
        self.assertEqual(book.total_value_cents(), 4 * 250 + 15 * 130 + 900)

    def test_add_rejects_bad_input(self):
        book = Inventory()
        for quantity, price in [(0, 100), (-1, 100), (1, -1)]:
            with self.assertRaises(ValueError):
                book.add("x", quantity, price)
        self.assertEqual(book.skus(), [])

    def test_total_value_sums_all_items(self):
        self.assertEqual(stocked().total_value_cents(), 4 * 250 + 10 * 120 + 900)
        self.assertEqual(Inventory().total_value_cents(), 0)

    def test_remove_reduces_stock(self):
        book = stocked()
        book.remove("apple", 3)
        self.assertEqual(book.quantity("apple"), 7)

    def test_remove_more_than_available_changes_nothing(self):
        book = stocked()
        with self.assertRaises(ValueError):
            book.remove("pear", 5)
        self.assertEqual(book.quantity("pear"), 4)

    def test_sold_out_sku_disappears(self):
        book = stocked()
        book.remove("fig", 1)
        self.assertEqual(book.skus(), ["apple", "pear"])
        self.assertEqual(book.quantity("fig"), 0)

    def test_unknown_sku(self):
        book = stocked()
        self.assertEqual(book.quantity("kiwi"), 0)
        with self.assertRaises(KeyError):
            book.remove("kiwi", 1)
        with self.assertRaises(KeyError):
            book.apply_discount("kiwi", 10)

    def test_skus_are_sorted(self):
        self.assertEqual(stocked().skus(), ["apple", "fig", "pear"])

    def test_low_stock_includes_threshold_and_is_sorted(self):
        book = stocked()
        self.assertEqual(book.low_stock(4), ["fig", "pear"])
        self.assertEqual(book.low_stock(0), [])
        self.assertEqual(book.low_stock(10), ["apple", "fig", "pear"])

    def test_discount_rounds_down_to_whole_cents(self):
        book = stocked()
        book.apply_discount("pear", 33)
        book.remove("apple", 10)
        book.remove("fig", 1)
        value = book.total_value_cents()
        self.assertIsInstance(value, int)
        self.assertEqual(value, 4 * 167)
        book.apply_discount("pear", 0)
        self.assertEqual(book.total_value_cents(), 4 * 167)
        book.apply_discount("pear", 100)
        self.assertEqual(book.total_value_cents(), 0)

    def test_discount_rejects_bad_percentages(self):
        book = stocked()
        for percent in (-1, 101):
            with self.assertRaises(ValueError):
                book.apply_discount("pear", percent)
        self.assertEqual(book.total_value_cents(), 4 * 250 + 10 * 120 + 900)


if __name__ == "__main__":
    unittest.main(verbosity=1)
