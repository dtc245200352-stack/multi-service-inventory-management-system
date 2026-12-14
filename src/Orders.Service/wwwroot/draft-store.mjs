const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
function validItems(items, allowEmpty = false) {
  return Array.isArray(items) && items.length >= (allowEmpty ? 0 : 1) && items.length <= 50 &&
    items.every(i => i && uuid.test(i.productId) && Number.isInteger(i.quantity) && i.quantity >= 1 && i.quantity <= 1000) &&
    new Set(items.map(i => i.productId.toLowerCase())).size === items.length;
}
export function createDraftStorage(storage, userId) {
  const key = 'stockflow:v1:' + userId;
  function read(suffix) { try { return JSON.parse(storage.getItem(key + suffix) || 'null'); } catch { return null; } }
  function write(suffix, data) { storage.setItem(key + suffix, JSON.stringify(data)); }
  return {
    loadDraft() {
      const value = read(':draft');
      return value && typeof value.customerName === 'string' && value.customerName.length <= 100 && validItems(value.items, true)
        ? value : { customerName: '', items: [] };
    },
    saveDraft(customerName, items, customerId) {
      if (typeof customerName !== 'string' || customerName.length > 100 || !validItems(items, true)) throw new Error('Giỏ hàng không hợp lệ.');
      write(':draft', { customerName, items, customerId: uuid.test(customerId) ? customerId : undefined });
    },
    loadPending() {
      const value = read(':pending');
      return value && uuid.test(value.key) && value.body && typeof value.body.customerName === 'string' &&
        value.body.customerName.trim().length >= 2 && value.body.customerName.length <= 100 && validItems(value.body.items) ? value : null;
    },
    savePending(value) {
      if (!uuid.test(value.key) || !validItems(value.body?.items)) throw new Error('Yêu cầu không hợp lệ.');
      write(':pending', value);
    },
    clearPending() { storage.removeItem(key + ':pending'); }
  };
}
