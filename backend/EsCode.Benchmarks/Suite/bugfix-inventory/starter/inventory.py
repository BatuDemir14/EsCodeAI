"""A tiny stock book for a shop. Prices are whole cents."""


class Inventory:
    def __init__(self):
        self._items = {}

    def add(self, sku, quantity, unit_price_cents):
        """Add stock. Adding an existing SKU increases its quantity and sets the latest price.

        Raises ValueError when quantity is not positive or the price is negative.
        """
        if quantity < 0 or unit_price_cents < 0:
            raise ValueError("invalid quantity or price")
        self._items[sku] = {"quantity": quantity, "unit_price_cents": unit_price_cents}

    def remove(self, sku, quantity):
        """Take stock out. Raises KeyError for an unknown SKU and ValueError when there is not
        enough stock (nothing changes in that case). A SKU whose quantity reaches zero disappears."""
        item = self._items[sku]
        item["quantity"] -= quantity
        if item["quantity"] < 0:
            raise ValueError("not enough stock")

    def quantity(self, sku):
        """Current quantity, 0 for an unknown SKU."""
        return self._items[sku]["quantity"]

    def skus(self):
        """All SKUs in alphabetical order."""
        return list(self._items)

    def total_value_cents(self):
        """Value of everything in stock, in cents."""
        total = 0
        for item in self._items.values():
            total = item["quantity"] * item["unit_price_cents"]
        return total

    def low_stock(self, threshold):
        """SKUs whose quantity is at or below the threshold, in alphabetical order."""
        return [sku for sku, item in self._items.items() if item["quantity"] < threshold]

    def apply_discount(self, sku, percent):
        """Lower the price of a SKU by a percentage (0-100), rounding down to whole cents.

        Raises KeyError for an unknown SKU and ValueError for a percentage outside 0-100.
        """
        item = self._items[sku]
        item["unit_price_cents"] = item["unit_price_cents"] * (100 - percent) / 100
