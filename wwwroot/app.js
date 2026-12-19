const app = document.querySelector("#app");
const lessons = window.COURSE_LESSONS;

// Keep the current screen state in one place so each page can be redrawn consistently.
const state = {
  tasks: [],
  route: window.location.hash.slice(1) || "tasks",
  drafts: readStoredValue("drafts", {}),
  completedTasks: readStoredValue("done", []),
  output: null,
  isRunning: false,
  searchText: "",
  selectedLesson: 0,
};

function readStoredValue(key, fallback) {
  try {
    const value = window.localStorage.getItem(key);
    return value === null ? fallback : JSON.parse(value);
  } catch {
    // A manually edited or outdated browser value should not prevent the app from opening.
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

function updateNavigation() {
  const selectedSection =
    state.route === "course" || state.route.startsWith("practice-")
      ? "course"
      : "tasks";

  document.querySelectorAll("[data-nav]").forEach((link) => {
    link.classList.toggle("active", link.dataset.nav === selectedSection);
  });
}

function render() {
  updateNavigation();

  if (state.route === "course") {
    window.renderCoursePage();
    return;
  }

  if (state.route.startsWith("practice-")) {
    window.renderPracticePage();
    return;
  }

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

  const emptyMessage = matchingTasks.length
    ? `<ul class="task-list">${taskRows}</ul>`
    : '<p class="empty-state">Задач не найдено. Попробуйте изменить запрос.</p>';

  app.innerHTML = `
    <p class="eyebrow">Практика C#</p>
    <h1 class="hero-title">Выберите задачу</h1>
    <p class="subtle">Решайте упражнения, запускайте проверки и постепенно собирайте свой веб-проект.</p>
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
      ${emptyMessage}
    </section>
    <p class="subtle">
      Решено: ${state.completedTasks.length} из ${state.tasks.length}.
      <a class="accent" href="#course">Открыть учебный курс →</a>
    </p>`;

  document.querySelector("#search").addEventListener("input", (event) => {
    state.searchText = event.target.value;
    renderTaskList();

    // Redrawing the filtered list replaces the input element, so restore its focus and caret.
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
      // Insert spaces instead of moving focus out of the editor.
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
    // Keep the user's current page if they navigated away while the code was running.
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

function synchronizeRoute() {
  state.route = window.location.hash.slice(1) || "tasks";
  render();
}

window.addEventListener("hashchange", synchronizeRoute);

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
