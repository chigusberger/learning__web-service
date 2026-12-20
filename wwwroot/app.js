const app = document.querySelector("#app");

// The app keeps only task-list and editor state. Exercise text comes from the C# API.
const state = {
  tasks: [],
  route: window.location.hash.slice(1) || "tasks",
  drafts: readStoredValue("drafts", {}),
  completedTasks: readStoredValue("done", []),
  output: null,
  isRunning: false,
  searchText: "",
};

function readStoredValue(key, fallback) {
  try {
    const storedValue = window.localStorage.getItem(key);
    return storedValue === null ? fallback : JSON.parse(storedValue);
  } catch {
    // Ignore damaged local data so an old browser value cannot block the app.
    return fallback;
  }
}

function saveStoredValue(key, value) {
  window.localStorage.setItem(key, JSON.stringify(value));
}

function escapeHtml(value = "") {
  const replacements = {
    "&": "&amp;",
    "<": "&lt;",
    ">": "&gt;",
    '"': "&quot;",
    "'": "&#39;",
  };

  return String(value).replace(/[&<>"']/g, (character) => replacements[character]);
}

function render() {
  const selectedTask = state.tasks.find((task) => task.id === state.route);

  if (selectedTask) {
    renderTask(selectedTask);
    return;
  }

  renderTaskList();
}

function renderTaskList() {
  const query = state.searchText.trim().toLowerCase();
  const matchingTasks = state.tasks.filter((task) => {
    const searchableText = `${task.title} ${task.topic} ${task.summary}`.toLowerCase();
    return searchableText.includes(query);
  });

  const taskRows = matchingTasks
    .map((task, index) => {
      const taskNumber = state.completedTasks.includes(task.id)
        ? "✓"
        : String(index + 1).padStart(2, "0");

      return `
        <li>
          <a class="task-row" href="#${escapeHtml(task.id)}">
            <span class="task-num">${taskNumber}</span>
            <span class="task-info">
              <strong>${escapeHtml(task.title)}</strong>
              <small>${escapeHtml(task.summary)}</small>
            </span>
            <span class="topic">${escapeHtml(task.topic)}</span>
            →
          </a>
        </li>`;
    })
    .join("");

  const taskList = matchingTasks.length
    ? `<ul class="task-list">${taskRows}</ul>`
    : '<p class="empty-state" role="status">Задач не найдено. Попробуйте изменить запрос.</p>';

  app.innerHTML = `
    <p class="eyebrow">Практика C#</p>
    <h1 class="hero-title">Выберите задачу</h1>
    <p class="subtle">Решайте упражнения и проверяйте результат прямо в редакторе.</p>
    <section class="panel task-library">
      <div class="task-toolbar">
        <strong>Упражнения <span class="subtle">${matchingTasks.length} / ${state.tasks.length}</span></strong>
        <input
          class="search"
          id="search"
          type="search"
          aria-label="Поиск задач"
          placeholder="Поиск задач…"
          value="${escapeHtml(state.searchText)}"
        >
      </div>
      ${taskList}
    </section>
    <p class="subtle">Решено: ${state.completedTasks.length} из ${state.tasks.length}.</p>`;

  document.querySelector("#search").addEventListener("input", (event) => {
    state.searchText = event.target.value;
    renderTaskList();

    // Filtering redraws the list, so return focus to the replacement search field.
    const searchInput = document.querySelector("#search");
    searchInput.focus();
    searchInput.setSelectionRange(searchInput.value.length, searchInput.value.length);
  });
}

function renderTask(task) {
  const code = state.drafts[task.id] ?? task.starter;
  const taskOutput = state.output?.taskId === task.id ? state.output.value : null;

  app.innerHTML = `
    <div class="task-head">
      <p class="eyebrow">Упражнение ${String(task.order).padStart(2, "0")} / ${state.tasks.length}</p>
      <h1>${escapeHtml(task.title)}</h1>
      <p class="subtle">${escapeHtml(task.summary)}</p>
    </div>
    <div class="workspace">
      <section class="panel editor" aria-label="Редактор кода">
        <div class="panel-head">&lt;/&gt; &nbsp; Редактор кода <span class="topic">C#</span></div>
        <div class="filebar"><span class="filetype">CS</span> Solution.cs</div>
        <div class="code-wrap">
          <div class="gutter" id="gutter" aria-hidden="true"></div>
          <textarea class="code-editor" id="editor" aria-label="Код на C#" spellcheck="false">${escapeHtml(code)}</textarea>
        </div>
        <div class="editor-footer">
          <button class="button" id="reset" ${state.isRunning ? "disabled" : ""}>↻ Сбросить</button>
          <span class="kbd" id="cursor">Строка 1</span>
          <button class="button button-primary" id="run" ${state.isRunning ? "disabled" : ""}>
            ▶ &nbsp;${state.isRunning ? "Компиляция…" : "Запустить"}
          </button>
        </div>
      </section>
      <div class="right-column">
        ${renderDescription(task)}
        ${renderOutputPanel(taskOutput)}
      </div>
    </div>
    <p class="subtle"><kbd class="kbd">Ctrl / ⌘</kbd> + <kbd class="kbd">Enter</kbd> — запустить код</p>`;

  connectEditor(task);
}

function renderDescription(task) {
  return `
    <section class="panel">
      <div class="panel-head">▤ &nbsp; Условие <span class="badge">Начальный</span></div>
      <div class="description">
        <span class="topic">${escapeHtml(task.topic)}</span>
        <p>${escapeHtml(task.description)}</p>
        <p class="subtle">${escapeHtml(task.note)}</p>
        <h3>Пример</h3>
        <div class="example">
          <div><span>Ввод</span>${escapeHtml(task.example)}</div>
          <div><span>Вывод</span><b class="accent">${escapeHtml(task.output)}</b></div>
        </div>
        <p class="subtle">${escapeHtml(task.explanation)}</p>
      </div>
    </section>`;
}

function renderOutputPanel(result) {
  return `
    <section class="panel output">
      <div class="panel-head">
        ›_ &nbsp; Результат выполнения
        <button class="button" id="clear">Очистить</button>
      </div>
      <div class="output-content">${renderResult(result)}</div>
    </section>`;
}

function renderResult(result) {
  if (state.isRunning) {
    return `
      <div class="center-empty">
        <strong>Компилирую и запускаю…</strong>
        <p class="subtle">Проверка решения по примерам.</p>
      </div>`;
  }

  if (!result) {
    return `
      <div class="center-empty">
        <strong>Результатов пока нет</strong>
        <p class="subtle">Нажмите «Запустить», чтобы проверить код.</p>
      </div>`;
  }

  if (result.error) {
    return `
      <p class="fail"><strong>Не удалось выполнить решение</strong></p>
      <p class="subtle">${escapeHtml(result.error)}</p>`;
  }

  const passedTests = result.cases.filter((testCase) => testCase.ok).length;
  const testRows = result.cases
    .map((testCase) => `
      <div class="result-row">
        <strong>${escapeHtml(testCase.label)}</strong>
        <span class="${testCase.ok ? "pass" : "fail"}">${escapeHtml(testCase.detail)}</span>
      </div>`)
    .join("");

  return `<strong>${passedTests} из ${result.cases.length} проверок пройдено</strong>${testRows}`;
}

function connectEditor(task) {
  const editor = document.querySelector("#editor");
  const lineNumbers = document.querySelector("#gutter");

  function updateEditorPosition() {
    const linesBeforeCaret = editor.value.slice(0, editor.selectionStart).split("\n");
    lineNumbers.textContent = editor.value
      .split("\n")
      .map((_, index) => index + 1)
      .join("\n");
    lineNumbers.scrollTop = editor.scrollTop;
    document.querySelector("#cursor").textContent = `Строка ${linesBeforeCaret.length}`;
  }

  editor.addEventListener("input", () => {
    state.drafts[task.id] = editor.value;
    saveStoredValue("drafts", state.drafts);
    updateEditorPosition();
  });
  editor.addEventListener("scroll", updateEditorPosition);
  editor.addEventListener("click", updateEditorPosition);
  editor.addEventListener("keyup", updateEditorPosition);
  editor.addEventListener("keydown", (event) => {
    if (event.key === "Tab") {
      // Keep Tab inside the code editor by inserting indentation spaces.
      event.preventDefault();
      editor.setRangeText("    ", editor.selectionStart, editor.selectionEnd, "end");
      editor.dispatchEvent(new Event("input"));
    }

    if ((event.ctrlKey || event.metaKey) && event.key === "Enter") {
      event.preventDefault();
      runTask(task, editor.value);
    }
  });

  updateEditorPosition();

  document.querySelector("#run").addEventListener("click", () => {
    runTask(task, editor.value);
  });
  document.querySelector("#reset").addEventListener("click", () => {
    state.drafts[task.id] = task.starter;
    state.output = null;
    saveStoredValue("drafts", state.drafts);
    renderTask(task);
  });
  document.querySelector("#clear").addEventListener("click", () => {
    state.output = null;
    renderTask(task);
  });
}

async function runTask(task, code) {
  if (state.isRunning) return;

  state.isRunning = true;
  state.output = { taskId: task.id, value: null };
  renderTask(task);

  try {
    const response = await fetch("/api/run", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ taskId: task.id, code }),
    });
    const result = await response.json();

    if (!response.ok) {
      throw new Error(result.error || "Ошибка запроса.");
    }

    state.output = { taskId: task.id, value: result };
    saveCompletionIfSuccessful(task.id, result);
  } catch (error) {
    state.output = {
      taskId: task.id,
      value: { error: error.message || "Не удалось связаться с сервером." },
    };
  } finally {
    state.isRunning = false;

    // If the user navigated away during a run, keep the page they chose open.
    if (state.route === task.id) {
      renderTask(task);
    } else {
      render();
    }
  }
}

function saveCompletionIfSuccessful(taskId, result) {
  const allTestsPassed =
    result.cases?.length > 0 && result.cases.every((testCase) => testCase.ok);

  if (!allTestsPassed || state.completedTasks.includes(taskId)) return;

  state.completedTasks.push(taskId);
  saveStoredValue("done", state.completedTasks);
}

window.addEventListener("hashchange", () => {
  state.route = window.location.hash.slice(1) || "tasks";
  render();
});

fetch("/api/tasks")
  .then((response) => {
    if (!response.ok) throw new Error("Сервер не смог загрузить задачи.");
    return response.json();
  })
  .then((tasks) => {
    state.tasks = tasks;
    render();
  })
  .catch((error) => {
    app.innerHTML = `<div class="note">${escapeHtml(error.message)} Обновите страницу или перезапустите приложение.</div>`;
  });
