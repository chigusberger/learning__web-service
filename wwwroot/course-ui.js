const LESSON_PROGRESS_KEY = "lessons";
const PRACTICE_ANSWERS_KEY = "practice-work";
const PRACTICE_STEPS_KEY = "practice-steps";

function readCourseStorage(key, fallback) {
  try {
    const value = window.localStorage.getItem(key);
    return value === null ? fallback : JSON.parse(value);
  } catch {
    // Bad local data should reset progress gracefully instead of breaking the course page.
    return fallback;
  }
}

function saveCourseStorage(key, value) {
  window.localStorage.setItem(key, JSON.stringify(value));
}

function renderCourseMenu(completedLessons) {
  return lessons
    .map((lesson, index) => {
      const selectedClass = index === state.selectedLesson ? "current" : "";
      const checkmark = completedLessons.includes(index) ? " ✓" : "";

      return `
        <a href="#course" data-lesson="${index}" class="lesson-link ${selectedClass}">
          <small>УРОК ${String(index + 1).padStart(2, "0")} · ${esc(lesson.time)}</small>
          ${esc(lesson.title)}${checkmark}
        </a>`;
    })
    .join("");
}

function renderLessonSections(lesson) {
  const theory = lesson.theory.map((paragraph) => `<p>${esc(paragraph)}</p>`).join("");
  const terms = lesson.terms.map((term) => `<li>${esc(term)}</li>`).join("");
  const tasks = lesson.tasks.map((task) => `<li>${esc(task)}</li>`).join("");

  return `
    <div class="goal">
      <strong>Цель урока</strong>
      <p>${esc(lesson.goal)}</p>
    </div>
    <h3>Разберём тему</h3>
    ${theory}
    <h3>Пример</h3>
    <pre>${esc(lesson.example)}</pre>
    <h3>Ключевые понятия</h3>
    <ul>${terms}</ul>
    <h3>Задания</h3>
    <ol>${tasks}</ol>
    <div class="branch">
      <strong>Ответвление по темпу</strong>
      <p>${esc(lesson.branch)}</p>
    </div>
    <div class="mini-project">
      <strong>Мини-проект</strong>
      <p>${esc(lesson.mini)}</p>
    </div>`;
}

window.renderCoursePage = function renderCoursePage() {
  const completedLessons = readCourseStorage(LESSON_PROGRESS_KEY, []);
  const lesson = lessons[state.selectedLesson];
  const completionPercent = Math.round((completedLessons.length / lessons.length) * 100);

  app.innerHTML = `
    <p class="eyebrow">Учебный маршрут · около 40–50 часов</p>
    <h1 class="hero-title">Курс: от C# к веб-сервису</h1>
    <p class="subtle">${lessons.length} уроков: объяснения, примеры, практика, ответвления по уровню и мини-проекты.</p>
    <div class="progress" style="margin:20px 0 6px">
      <span style="width:${completionPercent}%"></span>
    </div>
    <p class="subtle">Завершено уроков: ${completedLessons.length} из ${lessons.length}</p>
    <div class="course-layout">
      <aside class="panel course-menu">${renderCourseMenu(completedLessons)}</aside>
      <article class="panel lesson-body">
        <p class="eyebrow">Урок ${String(state.selectedLesson + 1).padStart(2, "0")} из ${lessons.length} · ${esc(lesson.time)}</p>
        <h2>${esc(lesson.title)}</h2>
        ${renderLessonSections(lesson)}
        <div class="practice-cta">
          <div>
            <strong>Интерактивная практика</strong>
            <p>Откройте рабочее окно, выполните шаги и сохраните решение как черновик.</p>
          </div>
          <a class="button button-primary" href="#practice-${state.selectedLesson}">Открыть задания урока →</a>
        </div>
        <div class="lesson-actions">
          <button class="button" id="prev" ${state.selectedLesson === 0 ? "disabled" : ""}>← Назад</button>
          <button class="button" id="mark">
            ${completedLessons.includes(state.selectedLesson) ? "Урок завершён ✓" : "Отметить урок завершённым"}
          </button>
          <button class="button" id="next" ${state.selectedLesson === lessons.length - 1 ? "disabled" : ""}>Далее →</button>
        </div>
      </article>
    </div>`;

  attachCourseMenuHandlers();
  attachLessonNavigationHandlers(completedLessons);
};

function attachCourseMenuHandlers() {
  document.querySelectorAll("[data-lesson]").forEach((link) => {
    link.addEventListener("click", () => {
      state.selectedLesson = Number(link.dataset.lesson);
      window.renderCoursePage();
    });
  });
}

function attachLessonNavigationHandlers(completedLessons) {
  document.querySelector("#prev").addEventListener("click", () => {
    state.selectedLesson -= 1;
    window.renderCoursePage();
  });
  document.querySelector("#next").addEventListener("click", () => {
    state.selectedLesson += 1;
    window.renderCoursePage();
  });
  document.querySelector("#mark").addEventListener("click", () => {
    if (!completedLessons.includes(state.selectedLesson)) {
      completedLessons.push(state.selectedLesson);
      saveCourseStorage(LESSON_PROGRESS_KEY, completedLessons);
    }

    window.renderCoursePage();
  });
}

function getPracticeLessonIndex(route) {
  const prefix = "practice-";
  const lessonIndex = Number(route.slice(prefix.length));
  const isValidIndex = Number.isInteger(lessonIndex) && lessonIndex >= 0 && lessonIndex < lessons.length;

  return isValidIndex ? lessonIndex : null;
}

function renderPracticeSteps(lesson, checkedSteps) {
  return lesson.tasks
    .map((task, index) => `
      <li>
        <label class="step-label">
          <input type="checkbox" data-step="${index}" ${checkedSteps.includes(index) ? "checked" : ""}>
          <span>${esc(task)}</span>
        </label>
      </li>`)
    .join("");
}

window.renderPracticePage = function renderPracticePage() {
  const lessonIndex = getPracticeLessonIndex(state.route);
  if (lessonIndex === null) {
    window.location.hash = "course";
    return;
  }

  state.selectedLesson = lessonIndex;
  const lesson = lessons[lessonIndex];
  const storageKey = `lesson-${lessonIndex}`;
  const answers = readCourseStorage(PRACTICE_ANSWERS_KEY, {});
  const stepProgress = readCourseStorage(PRACTICE_STEPS_KEY, {});
  const checkedSteps = stepProgress[storageKey] || [];

  app.innerHTML = `
    <p class="eyebrow">Интерактивная практика · урок ${String(lessonIndex + 1).padStart(2, "0")}</p>
    <h1 class="hero-title">${esc(lesson.title)}</h1>
    <p class="subtle">${esc(lesson.goal)}</p>
    <section class="panel practice-window">
      <div class="panel-head">
        Рабочее окно заданий
        <span class="topic">${lesson.tasks.length} шага</span>
      </div>
      <div class="description">
        <p>Выполняйте шаги по очереди. В поле можно писать код, план, схему или заметки. Черновик и отметки шагов сохраняются в этом браузере.</p>
        <ol class="practice-steps">${renderPracticeSteps(lesson, checkedSteps)}</ol>
        <label class="editor-label" for="practice-answer">Ваше решение и заметки</label>
        <textarea class="practice-editor" id="practice-answer" placeholder="Опишите решение, напишите код или зафиксируйте вопросы…">${esc(answers[storageKey] || "")}</textarea>
        <div class="practice-controls">
          <span class="subtle" id="save-status">Черновик сохранён автоматически</span>
          <button class="button" id="clear-answer">Очистить черновик</button>
        </div>
        <div class="branch"><strong>Ответвление по уровню</strong><p>${esc(lesson.branch)}</p></div>
        <div class="mini-project"><strong>Мини-проект урока</strong><p>${esc(lesson.mini)}</p></div>
        <div class="lesson-actions">
          <a class="button" href="#course">← Вернуться к уроку</a>
          <button class="button button-primary" id="finish-practice">Завершить практику</button>
        </div>
      </div>
    </section>`;

  attachPracticeAnswerHandler(storageKey, answers);
  attachPracticeStepHandlers(storageKey, stepProgress);
  attachPracticeActionHandlers(lessonIndex, storageKey, answers);
};

function attachPracticeAnswerHandler(storageKey, answers) {
  const answerField = document.querySelector("#practice-answer");
  answerField.addEventListener("input", () => {
    answers[storageKey] = answerField.value;
    saveCourseStorage(PRACTICE_ANSWERS_KEY, answers);
    document.querySelector("#save-status").textContent = "Черновик сохранён";
  });
}

function attachPracticeStepHandlers(storageKey, stepProgress) {
  document.querySelectorAll("[data-step]").forEach((checkbox) => {
    checkbox.addEventListener("change", () => {
      const currentSteps = stepProgress[storageKey] || [];
      const stepIndex = Number(checkbox.dataset.step);

      // Store each checked step once; unchecked steps are removed from the saved list.
      stepProgress[storageKey] = checkbox.checked
        ? [...new Set([...currentSteps, stepIndex])]
        : currentSteps.filter((savedIndex) => savedIndex !== stepIndex);

      saveCourseStorage(PRACTICE_STEPS_KEY, stepProgress);
    });
  });
}

function attachPracticeActionHandlers(lessonIndex, storageKey, answers) {
  const answerField = document.querySelector("#practice-answer");

  document.querySelector("#clear-answer").addEventListener("click", () => {
    answerField.value = "";
    answers[storageKey] = "";
    saveCourseStorage(PRACTICE_ANSWERS_KEY, answers);
    document.querySelector("#save-status").textContent = "Черновик очищен";
  });

  document.querySelector("#finish-practice").addEventListener("click", () => {
    const completedLessons = readCourseStorage(LESSON_PROGRESS_KEY, []);
    if (!completedLessons.includes(lessonIndex)) {
      completedLessons.push(lessonIndex);
      saveCourseStorage(LESSON_PROGRESS_KEY, completedLessons);
    }

    window.location.hash = "course";
  });
}
