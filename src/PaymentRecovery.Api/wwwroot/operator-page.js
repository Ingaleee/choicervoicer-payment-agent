import './payment-recovery-widget.js';

document.querySelector('#connection').addEventListener('submit', async event => {
  event.preventDefault();
  const input = document.querySelector('#operator-key');
  const token = input.value;
  const button = event.currentTarget.querySelector('button');
  const note = document.querySelector('#connection-note');
  button.disabled = true;
  note.hidden = true;
  input.value = '';
  try {
    const response = await fetch('/api/info', {
      headers: { Authorization: 'Bearer ' + token },
    });
    if (!response.ok) {
      throw new Error(response.status === 401 ? 'Ключ не подошёл. Проверьте ключ оператора' : 'Сервис недоступен. Повторите подключение');
    }

    const info = await response.json();
    document.querySelector('#demo-note').hidden = !info.demoMode;
    document.querySelector('payment-recovery-widget').configure({
      baseUrl: location.origin,
      token,
    });
  } catch (error) {
    note.textContent = error.message || 'Не удалось подключиться к сервису';
    note.hidden = false;
  } finally {
    button.disabled = false;
  }
});
