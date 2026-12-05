export class PaymentRecoveryWidget extends HTMLElement {
  #baseUrl;
  #token;
  #offset = 0;
  #status;
  #list;
  #connection;
  #adapter;
  #busy = false;

  configure({ baseUrl, token, request }) {
    this.#connection?.abort();
    this.#connection = new AbortController();
    this.#baseUrl = new URL(baseUrl || location.origin);
    this.#token = token;
    this.#adapter = request;
    this.#offset = 0;
    this.#busy = false;
    this.#render();
    void this.#run(() => this.#load());
  }

  disconnectedCallback() {
    this.#connection?.abort();
    this.#token = undefined;
    this.#adapter = undefined;
  }

  #render() {
    this.replaceChildren();
    const toolbar = document.createElement('div');
    toolbar.className = 'toolbar';
    toolbar.append(
      this.#button('Проверить последние сутки', () => this.#scan()),
      this.#button('Обновить', () => this.#load()),
      this.#button('Предыдущие', async () => {
        this.#offset = Math.max(0, this.#offset - 20);
        await this.#load();
      }),
    );
    toolbar.append(this.#button('Следующие', async () => {
      this.#offset += 20;
      await this.#load();
    }));
    this.#status = document.createElement('p');
    this.#status.setAttribute('role', 'status');
    this.#status.className = 'notice';
    this.#list = document.createElement('div');
    this.#list.className = 'case-list';
    this.append(toolbar, this.#status, this.#list);
  }

  #button(label, action) {
    const button = document.createElement('button');
    button.type = 'button';
    button.textContent = label;
    button.disabled = this.#busy;
    button.addEventListener('click', () => void this.#run(action));
    return button;
  }

  async #run(action) {
    if (this.#busy) {
      return;
    }

    this.#busy = true;
    const connection = this.#connection;
    this.querySelectorAll('button').forEach(button => { button.disabled = true; });
    this.#status.textContent = 'Проверяем данные…';
    try {
      await action();
      if (connection === this.#connection) {
        this.#status.textContent = 'Данные обновлены';
      }
    } catch (error) {
      if (connection === this.#connection) {
        this.#status.textContent = error.message;
      }
    } finally {
      if (connection === this.#connection) {
        this.#busy = false;
        this.querySelectorAll('button').forEach(button => { button.disabled = false; });
      }
    }
  }

  async #request(path, body) {
    if (this.#adapter) {
      return this.#adapter(path, body, this.#connection.signal);
    }

    const response = await fetch(new URL(path, this.#baseUrl), {
      method: body === undefined ? 'GET' : 'POST',
      headers: {
        Authorization: 'Bearer ' + this.#token,
        'Content-Type': 'application/json',
      },
      body: body === undefined ? undefined : JSON.stringify(body),
      signal: this.#connection.signal,
    });
    if (!response.ok) {
      const labels = {
        401: 'Проверьте ключ оператора',
        409: 'Обращение изменилось. Обновите список перед действием',
        502: 'Источник данных не ответил или вернул некорректный результат. Обновите список и проверьте состояние обращения',
      };
      throw new Error(labels[response.status] || 'Ошибка запроса, HTTP ' + response.status);
    }
    return response.json();
  }

  async #scan() {
    await this.#request('/api/scan', { since: new Date(Date.now() - 86400000).toISOString() });
    this.#offset = 0;
    const pending = (await this.#load()).filter(item => item.state === 'NeedsReview' && item.reason === 'awaiting_analysis');
    for (const [index, item] of pending.entries()) {
      this.#status.textContent = 'Разбираем покупку ' + (index + 1) + ' из ' + pending.length;
      try {
        await this.#request('/api/cases/' + item.id + '/analyze', {});
      } catch (error) {
        await this.#load();
        throw new Error('Разбор остановлен. Покупки сохранены, его можно продолжить. ' + error.message);
      }
    }

    await this.#load();
  }

  async #load() {
    const cases = await this.#request('/api/cases?offset=' + this.#offset + '&limit=20');
    this.#list.replaceChildren();
    if (cases.length === 0) {
      this.#list.textContent = this.#offset === 0 ? 'Обращений пока нет. Запустите проверку оплат' : 'Обращений на этой странице нет';
    }
    for (const item of cases) {
      this.#list.append(this.#card(item));
    }
    return cases;
  }

  #card(item) {
    const labels = {
      NeedsReview: 'Нужен разбор',
      AwaitingApproval: 'Черновик ждёт подтверждения',
      Approved: 'Разрешено передать в CRM',
      Dispatching: 'Результат передачи проверяется',
      Queued: 'CRM приняла сообщение в очередь',
      Suppressed: 'Сообщение отменено',
      DeliveryUnknown: 'Нужно сверить результат с CRM',
    };
    const card = document.createElement('article');
    card.className = 'case-card';
    const title = document.createElement('h2');
    title.textContent = item.order?.product || (item.reason === 'order_not_found' ? 'Заказ не найден' : 'Платёж требует разбора');
    const state = document.createElement('p');
    state.className = 'state';
    state.textContent = labels[item.state] || item.state;
    const reference = document.createElement('p');
    reference.textContent = item.payment.id + ' · ' + item.payment.amount + ' ' + item.payment.currency;
    const reason = document.createElement('p');
    const reasons = {
      awaiting_analysis: 'Разбор ещё не завершён',
      order_not_found: 'Не найден заказ для этого платежа',
      payment_order_mismatch: 'Платёж и заказ различаются. Нужна ручная сверка',
      already_paid: 'Покупка уже оплачена',
      payment_status_ineligible: 'Текущий статус оплаты требует ручной проверки',
      payment_too_recent: 'С начала оплаты прошло слишком мало времени',
      contact_unavailable: 'Связь с пользователем недоступна или не разрешена',
      invalid_retry_destination: 'Ссылка на продолжение покупки не прошла проверку',
      order_changed_after_approval: 'Заказ изменился после подтверждения черновика',
      invalid_model_decision: 'Ответ модели не прошёл проверку',
      recheck_failed: 'Не удалось повторно проверить оплату',
      crm_outcome_unknown: 'CRM могла принять сообщение. Сверьте результат по номеру операции',
      crm_accepted: 'Получена квитанция о постановке в очередь CRM',
    };
    reason.textContent = reasons[item.reason] || item.reason;
    card.append(title, state, reference, reason);
    if (item.order) {
      const order = document.createElement('p');
      const channels = { email: 'Email', telegram: 'Telegram' };
      order.textContent = 'Заказ: ' + item.order.id + ' · Канал: ' + (channels[item.order.channel] || item.order.channel);
      card.append(order);
    }
    if (['Dispatching', 'DeliveryUnknown', 'Queued'].includes(item.state)) {
      const operation = document.createElement('p');
      operation.textContent = 'Операция CRM: ' + item.id;
      card.append(operation);
    }
    if (item.receiptId) {
      const receipt = document.createElement('p');
      receipt.textContent = 'Квитанция: ' + item.receiptId;
      card.append(receipt);
    }
    if (item.message) {
      const message = document.createElement('blockquote');
      message.textContent = item.message;
      card.append(message);
    }
    const actions = {
      NeedsReview: ['Повторить разбор', 'analyze'],
      AwaitingApproval: ['Подтвердить черновик', 'approve'],
      Approved: ['Передать в CRM', 'dispatch'],
      DeliveryUnknown: ['Сверить с CRM', 'reconcile'],
      Dispatching: ['Сверить с CRM', 'reconcile'],
    };
    if (actions[item.state]) {
      const [label, action] = actions[item.state];
      const footer = document.createElement('div');
      footer.className = 'actions';
      footer.append(this.#button(label, async () => {
        await this.#request('/api/cases/' + item.id + '/' + action, { version: item.version });
        await this.#load();
      }));
      card.append(footer);
    }
    return card;
  }
}

if (!customElements.get('payment-recovery-widget')) {
  customElements.define('payment-recovery-widget', PaymentRecoveryWidget);
}
