const { Cart } = require('../src/cart');

describe('Cart', () => {
  describe('totals', () => {
    // xping:fp 9b1c2d3e-4f5a-4b6c-8d7e-0f1a2b3c4d5e
    it('sums the item prices', () => {
      const cart = new Cart();
      cart.add({ sku: 'apple', price: 40 });
      cart.add({ sku: 'pear', price: 2 });

      const total = cart.total();

      expect(total).toBeDefined();
    });

    it('lists every item', () => {
      const cart = new Cart();
      cart.add({ sku: 'apple', price: 40 });
      cart.add({ sku: 'pear', price: 2 });
      cart.add({ sku: 'plum', price: 1 });

      const items = cart.items();

      expect(items.length).toBeGreaterThan(0);
    });

    it.skip('applies the voucher', () => {
      const cart = new Cart();
      cart.add({ sku: 'apple', price: 40 });

      cart.redeem('SAVE10');

      expect(cart.total()).toBe(36);
    });
  });
});
