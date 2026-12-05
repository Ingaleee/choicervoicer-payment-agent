const states = {
  NeedsReview: { label: 'Нужен разбор', tone: 'amber', icon: 'spark' },
  AwaitingApproval: { label: 'Ждёт подтверждения', tone: 'rose', icon: 'file' },
  Approved: { label: 'Готово к передаче', tone: 'blue', icon: 'send' },
  Dispatching: { label: 'Проверяем передачу', tone: 'amber', icon: 'clock' },
  Queued: { label: 'В очереди CRM', tone: 'green', icon: 'check' },
  Suppressed: { label: 'Контакт отменён', tone: 'muted', icon: 'shield' },
  DeliveryUnknown: { label: 'Нужна сверка с CRM', tone: 'amber', icon: 'alert' },
};
const reasons = {
  awaiting_analysis: 'Платёж найден. Агент ещё не проверил заказ и не подготовил решение.',
  order_not_found: 'Заказ для этого платежа не найден. Автоматическое сообщение недоступно.',
  payment_order_mismatch: 'Данные платежа и заказа различаются. Нужна ручная сверка.',
  already_paid: 'Покупка уже оплачена. Напоминание не требуется.',
  payment_status_ineligible: 'Статус платежа требует ручной проверки.',
  payment_too_recent: 'С начала оплаты прошло слишком мало времени. Повторите разбор позже.',
  contact_unavailable: 'Связь не разрешена, канал недоступен или ещё действует ограничение частоты.',
  invalid_retry_destination: 'Ссылка на продолжение покупки не прошла проверку.',
  order_changed_after_approval: 'Заказ изменился после подтверждения. Старый черновик не передан.',
  invalid_model_decision: 'Ответ модели не прошёл проверку. Сообщение не разрешено к отправке.',
  recheck_failed: 'Не удалось повторно проверить оплату. Нужен новый разбор.',
  crm_outcome_unknown: 'CRM могла принять сообщение. Сверьте результат, чтобы не создавать повтор.',
  crm_accepted: 'CRM приняла сообщение в очередь. Это ещё не подтверждение доставки или оплаты.',
};
const groups = [
  { id: 'all', label: 'Все', states: Object.keys(states), icon: 'grid' },
  { id: 'approval', label: 'На подтверждение', states: ['AwaitingApproval'], icon: 'file' },
  { id: 'review', label: 'Разбор и сверка', states: ['NeedsReview', 'DeliveryUnknown', 'Dispatching'], icon: 'spark' },
  { id: 'ready', label: 'К передаче', states: ['Approved'], icon: 'send' },
  { id: 'closed', label: 'Обработаны', states: ['Queued', 'Suppressed'], icon: 'check' },
];
const paths = {
  spark: 'm12 3 2.5 6.5L21 12l-6.5 2.5L12 21l-2.5-6.5L3 12l6.5-2.5L12 3Z',
  search: 'm21 21-4.4-4.4M19 11a8 8 0 1 1-16 0 8 8 0 0 1 16 0Z',
  refresh: 'M20 7v5h-5M4 17v-5h5M6.1 7a7 7 0 0 1 11.6-2L20 8M4 16l2.3 3A7 7 0 0 0 18 17',
  file: 'M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8l-6-6Zm0 0v6h6M8 13h8M8 17h5',
  check: 'm5 12 4 4L19 6',
  clock: 'M12 8v5l3 2M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0Z',
  send: 'm22 2-7 20-4-9-9-4L22 2ZM11 13 22 2',
  shield: 'm12 3 8 3v6c0 5-8 9-8 9s-8-4-8-9V6l8-3Zm-4 9 3 3 5-6',
  alert: 'M12 8v5m0 3h.01M10.3 3.9 2.2 18a2 2 0 0 0 1.7 3h16.2a2 2 0 0 0 1.7-3L13.7 3.9a2 2 0 0 0-3.4 0Z',
  left: 'm14 6-6 6 6 6',
  right: 'm10 6 6 6-6 6',
  copy: 'M9 9h11v12H9zM5 15H3V3h12v2',
  grid: 'M3 3h7v7H3zM14 3h7v7h-7zM3 14h7v7H3zM14 14h7v7h-7z',
  link: 'm10 13 4-4m-6 7-1 1a4 4 0 0 1-6-6l4-4a4 4 0 0 1 6 0m2 1 1-1a4 4 0 0 1 6 6l-4 4a4 4 0 0 1-6 0',
};
const element = (tag, className, text) => {
  const node = document.createElement(tag);
  if (className) {
    node.className = className;
  }
  if (text !== undefined) {
    node.textContent = text;
  }
  return node;
};
const icon = name => {
  const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
  const attributes = {
    viewBox: '0 0 24 24',
    fill: 'none',
    stroke: 'currentColor',
    'stroke-width': '1.6',
    'stroke-linecap': 'round',
    'stroke-linejoin': 'round',
    'aria-hidden': 'true',
  };
  for (const [key, value] of Object.entries(attributes)) {
    svg.setAttribute(key, value);
  }
  const path = document.createElementNS(svg.namespaceURI, 'path');
  path.setAttribute('d', paths[name] || paths.file);
  svg.append(path);
  return svg;
};
const money = payment => {
  try {
    return new Intl.NumberFormat('ru-RU', { style: 'currency', currency: payment.currency, maximumFractionDigits: 2 }).format(payment.amount);
  } catch {
    return payment.amount + ' ' + payment.currency;
  }
};
const date = (value, timeOnly = false) => {
  const parsed = new Date(value);
  if (Number.isNaN(parsed.getTime())) {
    return 'Дата не указана';
  }
  return new Intl.DateTimeFormat('ru-RU', {
    timeZone: 'Europe/Moscow',
    ...(timeOnly ? {} : { day: 'numeric', month: 'short' }),
    hour: '2-digit',
    minute: '2-digit',
  }).format(parsed);
};
const title = item => item.order?.product || (item.reason === 'order_not_found' ? 'Заказ не найден' : 'Незавершённая покупка');
const channel = item => ({ telegram: 'Telegram', email: 'Email' }[item.order?.channel] || 'Канал не выбран');
const state = item => states[item.state] || { label: 'Нужна проверка', tone: 'amber', icon: 'alert' };

export class PaymentRecoveryWidget extends HTMLElement {
  #connection;
  #baseUrl;
  #token;
  #adapter;
  #cases = [];
  #offset = 0;
  #hasNext = false;
  #selected;
  #filter = 'all';
  #query = '';
  #busy = false;
  #loaded = false;
  #loadFailed = false;
  #status;
  #notice;
  #progress;
  #summary;
  #filters;
  #list;
  #detail;
  #count;
  #page;
  #next;
  #previous;

  configure({ baseUrl, token, request }) {
    this.#connection?.abort();
    this.#connection = new AbortController();
    this.#baseUrl = new URL(baseUrl || location.origin);
    this.#token = token;
    this.#adapter = request;
    this.#cases = [];
    this.#offset = 0;
    this.#selected = undefined;
    this.#filter = 'all';
    this.#query = '';
    this.#busy = false;
    this.#loaded = false;
    this.#loadFailed = false;
    delete this.dataset.detail;
    this.#render();
    void this.#run(() => this.#load(), 'Загружаем обращения');
  }

  disconnectedCallback() {
    this.#connection?.abort();
    this.#token = undefined;
    this.#adapter = undefined;
  }

  #button(label, action, className = 'recovery-button', iconName, request = false) {
    const button = element('button', className);
    button.type = 'button';
    if (iconName) {
      button.append(icon(iconName));
    }
    button.append(element('span', '', label));
    if (request) {
      button.dataset.request = 'true';
    }
    button.addEventListener('click', () => {
      if (request) {
        void this.#run(action, label);
      } else {
        action();
      }
    });
    return button;
  }

  #render() {
    this.classList.add('recovery-workspace');
    this.replaceChildren();
    const header = element('header', 'recovery-heading');
    const intro = element('div');
    const overline = element('p', 'recovery-eyebrow', 'ПЛАТЁЖНЫЙ АГЕНТ');
    overline.prepend(icon('spark'));
    intro.append(
      overline,
      element('h2', '', 'Незавершённые покупки'),
      element('p', 'recovery-description', 'Агент проверит оплату и предложит сообщение. Решение о передаче в CRM остаётся за вами.'),
    );
    const tools = element('div', 'recovery-heading-actions');
    const refresh = this.#button('Обновить', () => this.#load(), 'recovery-button recovery-button-quiet', 'refresh', true);
    const scan = this.#button('Проверить оплаты', () => this.#scan(), 'recovery-button recovery-button-primary', 'spark', true);
    tools.append(refresh, scan);
    header.append(intro, tools);
    const update = element('div', 'recovery-update');
    this.#status = element('span', '', 'Подключаемся к агенту');
    this.#status.setAttribute('role', 'status');
    this.#status.setAttribute('aria-live', 'polite');
    update.append(element('span', 'recovery-status-dot'), this.#status, element('span', 'recovery-scope', 'Поиск за последние 24 часа'));
    this.#notice = element('div', 'recovery-notice');
    this.#notice.setAttribute('role', 'alert');
    this.#notice.hidden = true;
    this.#progress = element('progress', 'recovery-progress');
    this.#progress.setAttribute('aria-label', 'Прогресс разбора покупок');
    this.#progress.hidden = true;
    this.#summary = element('div', 'recovery-summary');
    this.#summary.setAttribute('aria-label', 'Статусы на текущей странице');
    const scope = element('p', 'recovery-summary-caption', 'Обзор текущей страницы · до 20 обращений');
    const workspace = element('div', 'recovery-board');
    const queue = element('section', 'recovery-queue');
    const queueHeader = element('div', 'recovery-queue-header');
    this.#count = element('span', 'recovery-count', '0');
    const queueTitle = element('h3', '', 'Обращения');
    queueTitle.append(this.#count);
    queueHeader.append(queueTitle, element('span', 'recovery-subtle', 'Сначала новые'));
    const searchLabel = element('label', 'recovery-search');
    searchLabel.append(icon('search'));
    const search = element('input');
    search.type = 'search';
    search.placeholder = 'Найти покупку или платёж';
    search.setAttribute('aria-label', 'Поиск по текущей странице');
    search.addEventListener('input', () => {
      this.#query = search.value;
      this.#renderContent();
    });
    searchLabel.append(search);
    this.#filters = element('div', 'recovery-filters');
    this.#filters.setAttribute('role', 'group');
    this.#filters.setAttribute('aria-label', 'Фильтр обращений');
    this.#list = element('div', 'recovery-case-list');
    this.#list.setAttribute('aria-label', 'Список обращений');
    const pagination = element('nav', 'recovery-pagination');
    pagination.setAttribute('aria-label', 'Страницы обращений');
    this.#previous = this.#button('Назад', () => this.#changePage(-20), 'recovery-button recovery-button-quiet', 'left', true);
    this.#next = this.#button('Далее', () => this.#changePage(20), 'recovery-button recovery-button-quiet', 'right', true);
    this.#page = element('span');
    pagination.append(this.#previous, this.#page, this.#next);
    queue.append(queueHeader, searchLabel, this.#filters, this.#list, pagination);
    this.#detail = element('section', 'recovery-detail');
    this.#detail.setAttribute('aria-label', 'Выбранное обращение');
    this.#detail.tabIndex = -1;
    workspace.append(queue, this.#detail);
    const footer = element('footer', 'recovery-footnote');
    footer.append(
      icon('shield'),
      element('span', '', 'Оплату и разрешение на связь проверяем повторно перед передачей. Принятое в очередь сообщение не отправляется повторно.'),
    );
    this.append(header, update, this.#notice, this.#progress, this.#summary, scope, workspace, footer);
    this.#renderContent();
  }

  #countGroup(group) {
    return this.#cases.filter(item => group.states.includes(item.state)).length;
  }

  #renderContent(preserveSelection = false) {
    this.#summary.replaceChildren();
    for (const group of groups.filter(group => group.id !== 'all')) {
      const tile = this.#button('', () => this.#chooseFilter(group.id), 'recovery-metric');
      tile.dataset.group = group.id;
      tile.setAttribute('aria-pressed', String(this.#filter === group.id));
      const top = element('span', 'recovery-metric-top');
      top.append(element('span', '', group.label), icon(group.icon));
      tile.replaceChildren(top, element('strong', '', this.#loaded ? String(this.#countGroup(group)) : '—'));
      this.#summary.append(tile);
    }
    this.#filters.replaceChildren();
    for (const group of groups) {
      const button = this.#button(group.label, () => this.#chooseFilter(group.id), 'recovery-filter');
      button.dataset.filter = group.id;
      button.setAttribute('aria-pressed', String(this.#filter === group.id));
      button.append(element('span', 'recovery-filter-count', String(this.#countGroup(group))));
      this.#filters.append(button);
    }
    const group = groups.find(item => item.id === this.#filter);
    const query = this.#query.trim().toLocaleLowerCase('ru');
    const visible = this.#cases.filter(item => {
      const values = [title(item), item.payment.id, item.order?.id, channel(item), state(item).label];
      return group.states.includes(item.state) &&
        values.some(value => value?.toLocaleLowerCase('ru').includes(query));
    });
    this.#count.textContent = String(visible.length);
    const candidates = preserveSelection ? this.#cases : visible;
    if (!candidates.some(item => item.id === this.#selected)) {
      this.#selected = visible.find(item => item.state === 'AwaitingApproval')?.id || visible[0]?.id;
    }
    this.#list.replaceChildren();
    if (!this.#loaded && !this.#loadFailed) {
      for (let index = 0; index < 3; index++) {
        this.#list.append(element('div', 'recovery-skeleton'));
      }
    } else if (!visible.length) {
      const empty = element('div', 'recovery-list-empty');
      const heading = this.#loadFailed ? 'Список не загружен' : this.#cases.length ? 'Ничего не найдено' : 'Обращений пока нет';
      const description = this.#loadFailed ? 'Обновите данные, чтобы продолжить работу' : this.#cases.length ? 'Попробуйте другой запрос или фильтр' : 'Запустите проверку, чтобы найти незавершённые оплаты';
      empty.append(icon('search'), element('strong', '', heading), element('p', '', description));
      if (this.#query || this.#filter !== 'all') {
        empty.append(this.#button('Сбросить фильтры', () => {
          this.#query = '';
          this.querySelector('input[type="search"]').value = '';
          this.#chooseFilter('all');
        }, 'recovery-button recovery-button-quiet'));
      }
      this.#list.append(empty);
    }
    for (const item of visible) {
      const row = this.#button('', () => {
        this.#selected = item.id;
        this.dataset.detail = 'true';
        this.#renderContent();
        this.#detail.focus({ preventScroll: true });
        if (this.clientWidth <= 800) {
          this.#detail.scrollIntoView({ behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth', block: 'start' });
        }
      }, 'recovery-case');
      row.setAttribute('aria-label', title(item) + ', ' + money(item.payment) + ', ' + state(item).label);
      row.setAttribute('aria-current', String(item.id === this.#selected));
      row.dataset.caseId = item.id;
      const line = element('span', 'recovery-case-top');
      line.append(element('strong', '', title(item)), element('span', 'recovery-case-amount', money(item.payment)));
      const middle = element('span', 'recovery-case-meta');
      middle.append(this.#badge(item), element('span', '', date(item.updatedAt)));
      const bottom = element('span', 'recovery-case-bottom');
      bottom.append(element('span', '', channel(item)), element('span', '', '№ ' + item.payment.id.slice(-8)), icon('right'));
      row.replaceChildren(line, middle, bottom);
      this.#list.append(row);
    }
    this.#page.textContent = 'Страница ' + (Math.floor(this.#offset / 20) + 1);
    const selected = this.#cases.find(item => item.id === this.#selected);
    this.#renderDetail(selected);
    if (selected && !visible.includes(selected)) {
      const context = element('div', 'recovery-filter-context');
      context.append(
        element('p', '', 'Статус изменился. Это обращение больше не входит в выбранный фильтр.'),
        this.#button('Показать все', () => this.#chooseFilter('all'), 'recovery-button recovery-button-text'),
      );
      this.#detail.prepend(context);
    }
    this.#syncBusy();
  }

  #chooseFilter(filter) {
    const fromMetric = document.activeElement?.classList.contains('recovery-metric');
    this.#filter = filter;
    delete this.dataset.detail;
    this.#renderContent();
    this.querySelector(fromMetric ? '[data-group="' + filter + '"]' : '[data-filter="' + filter + '"]')?.focus({ preventScroll: true });
  }

  #badge(item) {
    const current = state(item);
    const badge = element('span', 'recovery-badge recovery-tone-' + current.tone, current.label);
    badge.prepend(icon(current.icon));
    return badge;
  }

  #renderDetail(item) {
    const technicalOpen = this.#detail.querySelector('details')?.open;
    this.#detail.replaceChildren();
    if (!item) {
      const placeholder = element('div', 'recovery-detail-placeholder');
      const heading = this.#loadFailed ? 'Не удалось получить данные' : this.#loaded ? 'Всё важное - в одном обращении' : 'Загружаем данные';
      const description = this.#loadFailed ? 'Сохранённые обращения остаются в сервисе. Повторите обновление.' : this.#loaded ? 'Выберите покупку в списке. Здесь появятся решение агента, текст и следующее действие.' : 'Получаем текущие статусы и сохранённые решения';
      placeholder.append(
        icon(this.#loadFailed ? 'alert' : this.#loaded ? 'file' : 'clock'),
        element('h3', '', heading),
        element('p', '', description),
      );
      this.#detail.append(placeholder);
      return;
    }
    const header = element('header', 'recovery-detail-header');
    const back = this.#button('К списку обращений', () => {
      delete this.dataset.detail;
      this.querySelector('[data-case-id="' + item.id + '"]')?.focus({ preventScroll: true });
    }, 'recovery-button recovery-button-text recovery-back', 'left');
    const top = element('div', 'recovery-detail-top');
    top.append(this.#badge(item), element('span', 'recovery-subtle', 'Изменено ' + date(item.updatedAt) + ' МСК'));
    const heading = element('div', 'recovery-detail-title');
    heading.append(element('h3', '', title(item)), element('strong', 'recovery-detail-amount', money(item.payment)));
    header.append(back, top, heading);
    const facts = element('dl', 'recovery-facts');
    const paymentStatuses = {
      pending: 'Ожидает оплаты',
      canceled: 'Отменён',
      succeeded: 'Оплачен',
      waiting_for_capture: 'Ожидает списания',
    };
    const paymentFacts = [
      ['Платёж', paymentStatuses[item.payment.status] || 'Нужна проверка'],
      ['Канал', channel(item)],
      ['Создан', date(item.payment.createdAt) + ' МСК'],
    ];
    for (const [label, value] of paymentFacts) {
      const fact = element('div');
      fact.append(element('dt', '', label), element('dd', '', value));
      facts.append(fact);
    }
    const body = element('div', 'recovery-detail-body');
    const decision = element('section', 'recovery-decision');
    const decisionTitle = element('h4', '', item.state === 'Suppressed' ? 'Почему контакт отменён' : 'Решение агента');
    decisionTitle.prepend(icon(state(item).icon));
    decision.append(decisionTitle, element('p', '', reasons[item.reason] || item.reason));
    body.append(decision);
    if (item.order) {
      const checks = element('div', 'recovery-checks');
      checks.setAttribute('aria-label', 'Результат последнего разбора');
      const matched = item.payment.id === item.order.paymentId &&
        item.payment.amount === item.order.amount &&
        item.payment.currency === item.order.currency;
      const results = [
        [true, 'Заказ найден'],
        [matched, matched ? 'Сумма совпадает' : 'Есть расхождение'],
        [item.order.canContact, item.order.canContact ? 'Связь разрешена' : 'Связь недоступна'],
      ];
      for (const [valid, label] of results) {
        const check = element('span', valid ? 'recovery-check' : 'recovery-check recovery-check-warning', label);
        check.prepend(icon(valid ? 'check' : 'alert'));
        checks.append(check);
      }
      body.append(checks, element('p', 'recovery-checks-note', 'По данным последнего разбора. Перед передачей проверим ещё раз.'));
    }
    if (item.message) {
      const preview = element('section', 'recovery-message');
      const previewHeader = element('div', 'recovery-message-header');
      const copy = this.#button('Скопировать', () => {
        void this.#copy(item.message);
      }, 'recovery-button recovery-button-text', 'copy');
      previewHeader.append(element('h4', '', 'Сообщение клиенту'), copy);
      const destination = element('p', 'recovery-message-destination', channel(item) + ' · Пользователь ' + (item.order?.customerId.slice(-8) || 'не определён'));
      preview.append(previewHeader, destination, element('blockquote', '', item.message));
      const url = this.#retryLink(item.order?.retryUrl);
      if (url) {
        const link = element('a', 'recovery-retry-link', 'Ссылка на продолжение покупки');
        link.href = url;
        link.target = '_blank';
        link.rel = 'noopener noreferrer';
        link.prepend(icon('link'));
        preview.append(link, element('p', 'recovery-subtle', 'CRM добавит эту проверенную ссылку к сообщению'));
      }
      body.append(preview);
    }
    const technical = element('details', 'recovery-technical');
    technical.open = Boolean(technicalOpen);
    technical.append(element('summary', '', 'Идентификаторы и квитанция'));
    const identifiers = element('dl');
    const identifierValues = [
      ['Платёж', item.payment.id],
      ['Заказ', item.order?.id],
      ['Операция CRM', item.id],
      ['Квитанция', item.receiptId],
      ['Ревизия', item.version],
    ];
    for (const [label, value] of identifierValues) {
      if (value === undefined || value === null) {
        continue;
      }
      const identifier = element('div');
      identifier.append(element('dt', '', label), element('dd', '', String(value)));
      identifiers.append(identifier);
    }
    technical.append(identifiers);
    body.append(technical);
    const action = element('footer', 'recovery-action');
    const actions = {
      NeedsReview: ['Разобрать покупку', 'analyze', 'Агент заново проверит факты и предложит следующее действие.', 'spark'],
      AwaitingApproval: ['Подтвердить черновик', 'approve', 'Подтверждается этот текст. Отдельная передача в CRM будет следующим шагом.', 'check'],
      Approved: ['Передать в CRM', 'dispatch', 'Повторно проверим оплату и разрешение на связь, затем создадим одну задачу.', 'send'],
      DeliveryUnknown: ['Сверить с CRM', 'reconcile', 'Только проверка принятой операции. Повторной отправки не будет.', 'refresh'],
      Dispatching: ['Сверить с CRM', 'reconcile', 'Результат передачи ещё не подтверждён. Безопасно запросите квитанцию.', 'refresh'],
    };
    if (actions[item.state]) {
      const [label, command, description, actionIcon] = actions[item.state];
      action.append(
        element('p', '', description),
        this.#button(label, () => this.#command(item, command), 'recovery-button recovery-button-primary', actionIcon, true),
      );
    } else {
      const success = element('div', 'recovery-result recovery-tone-' + state(item).tone);
      const heading = item.state === 'Queued' ? 'Передано в очередь CRM' : 'Сообщение не будет передано';
      const description = item.state === 'Queued'
        ? 'Квитанция сохранена. Доставка и новая оплата отслеживаются в CRM.'
        : 'Причина отмены указана выше. Подтверждение и отправка недоступны.';
      success.append(icon(state(item).icon), element('strong', '', heading));
      action.append(success, element('p', '', description));
    }
    this.#detail.append(header, facts, body, action);
  }

  #retryLink(value) {
    try {
      const url = new URL(value);
      return url.protocol === 'https:' && url.hostname === 'app.choicervoicer.ru' && !url.username && !url.password && !url.port ? url.href : null;
    } catch {
      return null;
    }
  }

  async #copy(text) {
    try {
      await navigator.clipboard.writeText(text);
      this.#status.textContent = 'Текст сообщения скопирован';
    } catch {
      this.#showError('Не удалось скопировать. Выделите текст сообщения и скопируйте его вручную.');
    }
  }

  #syncBusy() {
    this.setAttribute('aria-busy', String(this.#busy));
    for (const button of this.querySelectorAll('button[data-request]')) {
      button.disabled = this.#busy;
    }
    this.#previous.disabled = this.#busy || this.#offset === 0;
    this.#next.disabled = this.#busy || !this.#hasNext;
  }

  #showError(message) {
    this.#notice.replaceChildren(
      icon('alert'),
      element('div', '', message),
      this.#button('Обновить данные', () => this.#load(), 'recovery-button recovery-button-quiet', 'refresh', true),
    );
    this.#notice.hidden = false;
    this.#notice.scrollIntoView({ block: 'nearest', behavior: 'instant' });
  }

  async #run(action, label) {
    if (this.#busy || this.#connection.signal.aborted) {
      return;
    }
    const connection = this.#connection;
    this.#busy = true;
    this.#notice.hidden = true;
    this.#status.textContent = label + '…';
    this.#syncBusy();
    try {
      await action();
      if (connection === this.#connection && !connection.signal.aborted) {
        this.#status.textContent = 'Обновлено в ' + date(new Date(), true) + ' МСК';
      }
    } catch (error) {
      if (connection === this.#connection && !connection.signal.aborted) {
        if (!this.#loaded) {
          this.#loadFailed = true;
          this.#renderContent();
        }
        const errors = {
          401: 'Сессия истекла. Войдите в аккаунт заново.',
          403: 'Для работы с агентом нужны права администратора.',
          409: 'Обращение изменилось. Данные обновлены - проверьте новый статус перед действием.',
          502: 'Один из сервисов не ответил. Обращения сохранены. Обновите данные, чтобы продолжить.',
          503: 'Сервис временно недоступен. Сохранённые обращения не потеряны.',
        };
        this.#showError(errors[error.status] || error.message || 'Не удалось выполнить действие. Обновите данные перед повтором.');
        this.#status.textContent = 'Нужно внимание';
      }
    } finally {
      if (connection === this.#connection) {
        this.#busy = false;
        this.#progress.hidden = true;
        this.#syncBusy();
      }
    }
  }

  async #request(path, body) {
    const connection = this.#connection;
    let result;
    if (this.#adapter) {
      result = await this.#adapter(path, body, connection.signal);
    } else {
      const response = await fetch(new URL(path, this.#baseUrl), {
        method: body === undefined ? 'GET' : 'POST',
        headers: { Authorization: 'Bearer ' + this.#token, 'Content-Type': 'application/json' },
        body: body === undefined ? undefined : JSON.stringify(body),
        signal: connection.signal,
      });
      if (!response.ok) {
        const error = new Error('Не удалось выполнить запрос, HTTP ' + response.status);
        error.status = response.status;
        throw error;
      }

      result = await response.json();
    }
    if (connection !== this.#connection || connection.signal.aborted) {
      throw new DOMException('Подключение изменилось', 'AbortError');
    }
    return result;
  }

  async #scan() {
    await this.#request('/api/scan', { since: new Date(Date.now() - 86400000).toISOString() });
    this.#offset = 0;
    const pending = (await this.#load()).filter(item => item.state === 'NeedsReview' && item.reason === 'awaiting_analysis');
    this.#progress.max = pending.length || 1;
    this.#progress.value = 0;
    this.#progress.hidden = pending.length === 0;
    for (const [index, item] of pending.entries()) {
      this.#status.textContent = 'Разбираем покупку ' + (index + 1) + ' из ' + pending.length;
      try {
        await this.#request('/api/cases/' + item.id + '/analyze', {});
      } catch (error) {
        await this.#load();
        throw error;
      }
      this.#progress.value = index + 1;
      await this.#load();
    }
  }

  async #command(item, command) {
    try {
      await this.#request('/api/cases/' + item.id + '/' + command, { version: item.version });
    } catch (error) {
      await this.#load();
      throw error;
    }
    await this.#load();
    this.#detail.focus({ preventScroll: true });
    this.#detail.scrollIntoView({ block: 'start', behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth' });
  }

  async #changePage(delta) {
    const previous = this.#offset;
    this.#offset = Math.max(0, this.#offset + delta);
    try {
      await this.#load();
    } catch (error) {
      this.#offset = previous;
      throw error;
    }
  }

  async #load() {
    const rows = await this.#request('/api/cases?offset=' + this.#offset + '&limit=20');
    if (!Array.isArray(rows)) {
      throw new Error('Сервер вернул некорректный список. Обновите подключение.');
    }
    this.#cases = rows;
    this.#loaded = true;
    this.#loadFailed = false;
    this.#hasNext = rows.length === 20;
    this.#renderContent(true);
    return rows;
  }
}

if (!customElements.get('payment-recovery-widget')) {
  customElements.define('payment-recovery-widget', PaymentRecoveryWidget);
}
