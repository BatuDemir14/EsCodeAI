"""A tiny stock book for a shop. Prices are whole cents."""


class Inventory:
    def __init__(self):
        self._items = {}

    def add(self, sku, quantity, unit_price_cents):
        """Add stock. Adding an existing SKU increases its quantity and sets the latest price.

        Raises ValueError when quantity is not positive or the price is negative.
        """
        if quantity <= 0 or unit_price_cents < 0:
            raise ValueError("invalid quantity or price")
        item = self._items.setdefault(sku, {"quantity": 0, "unit_price_cents": unit_price_cents})
        item["quantity"] += quantity
        item["unit_price_cents"] = unit_price_cents

    def remove(self, sku, quantity):
        """Take stock out. Raises KeyError for an unknown SKU and ValueError when there is not
        enough stock (nothing changes in that case). A SKU whose quantity reaches zero disappears."""
        item = self._items[sku]
        if quantity > item["quantity"]:
            raise ValueError("not enough stock")
        item["quantity"] -= quantity
        if item["quantity"] == 0:
            del self._items[sku]

    def quantity(self, sku):
        """Current quantity, 0 for an unknown SKU."""
        item = self._items.get(sku)
        return item["quantity"] if item else 0

    def skus(self):
        """All SKUs in alphabetical order."""
        return sorted(self._items)

    def total_value_cents(self):
        """Value of everything in stock, in cents."""
        return sum(item["quantity"] * item["unit_price_cents"] for item in self._items.values())

    def low_stock(self, threshold):
        """SKUs whose quantity is at or below the threshold, in alphabetical order."""
        return sorted(sku for sku, item in self._items.items() if item["quantity"] <= threshold)

    def apply_discount(self, sku, percent):
        """Lower the price of a SKU by a percentage (0-100), rounding down to whole cents.

        Raises KeyError for an unknown SKU and ValueError for a percentage outside 0-100.
        """
        item = self._items[sku]
        if not 0 <= percent <= 100:
            raise ValueError("percent must be between 0 and 100")
        item["unit_price_cents"] = item["unit_price_cents"] * (100 - percent) // 100
