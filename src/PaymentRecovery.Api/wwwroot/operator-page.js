import './payment-recovery-widget.js';

document.querySelector('#connection').addEventListener('submit', event => {
  event.preventDefault();
  const input = document.querySelector('#operator-key');
  document.querySelector('payment-recovery-widget').configure({
    baseUrl: location.origin,
    token: input.value,
  });
  input.value = '';
});
