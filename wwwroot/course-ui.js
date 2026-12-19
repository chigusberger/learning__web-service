window.renderCoursePage = function () {
  const done = JSON.parse(localStorage.getItem('lessons') || '[]');
  const lesson = lessons[state.lesson];
  app.innerHTML = `<p class="eyebrow">Учебный маршрут · около 40–50 часов</p>
    <h1 class="hero-title">Курс: от C# к веб-сервису</h1>
    <p class="subtle">${lessons.length} уроков: объяснения, примеры, практика, ответвления по уровню и мини-проекты.</p>
    <div class="progress" style="margin:20px 0 6px"><span style="width:${Math.round(done.length / lessons.length * 100)}%"></span></div>
    <p class="subtle">Завершено уроков: ${done.length} из ${lessons.length}</p>
    <div class="course-layout"><aside class="panel course-menu">${lessons.map((item, index) => `<a href="#course" data-lesson="${index}" class="lesson-link ${index === state.lesson ? 'current' : ''}"><small>УРОК ${String(index + 1).padStart(2, '0')} · ${esc(item.time)}</small>${esc(item.title)}${done.includes(index) ? ' ✓' : ''}</a>`).join('')}</aside>
    <article class="panel lesson-body"><p class="eyebrow">Урок ${String(state.lesson + 1).padStart(2, '0')} из ${lessons.length} · ${esc(lesson.time)}</p><h2>${esc(lesson.title)}</h2>
    <div class="goal"><b>Цель урока</b><p>${esc(lesson.goal)}</p></div>
    <h3>Разберём тему</h3>${lesson.theory.map(paragraph => `<p>${esc(paragraph)}</p>`).join('')}
    <h3>Пример</h3><pre>${esc(lesson.example)}</pre>
    <h3>Ключевые понятия</h3><ul>${lesson.terms.map(term => `<li>${esc(term)}</li>`).join('')}</ul>
    <h3>Задания</h3><ol>${lesson.tasks.map(task => `<li>${esc(task)}</li>`).join('')}</ol>
    <div class="branch"><b>Ответвление по темпу</b><p>${esc(lesson.branch)}</p></div>
    <div class="mini-project"><b>Мини-проект</b><p>${esc(lesson.mini)}</p></div>
    <div class="practice-cta"><div><b>Интерактивная практика</b><p>Откройте рабочее окно, выполните шаги и сохраните решение как черновик.</p></div><a class="button button-primary" href="#practice-${state.lesson}">Открыть задания урока →</a></div>
    <div class="lesson-actions"><button class="button" id="prev" ${state.lesson === 0 ? 'disabled' : ''}>← Назад</button><button class="button" id="mark">${done.includes(state.lesson) ? 'Урок завершён ✓' : 'Отметить урок завершённым'}</button><button class="button" id="next" ${state.lesson === lessons.length - 1 ? 'disabled' : ''}>Далее →</button></div></article></div>`;
  document.querySelectorAll('[data-lesson]').forEach(link => link.onclick = () => { state.lesson = Number(link.dataset.lesson); window.renderCoursePage(); });
  document.querySelector('#prev').onclick = () => { state.lesson--; window.renderCoursePage(); };
  document.querySelector('#next').onclick = () => { state.lesson++; window.renderCoursePage(); };
  document.querySelector('#mark').onclick = () => { if (!done.includes(state.lesson)) done.push(state.lesson); localStorage.setItem('lessons', JSON.stringify(done)); window.renderCoursePage(); };
};

window.renderPracticePage = function () {
  const index = Number(state.route.slice('practice-'.length));
  if (!Number.isInteger(index) || index < 0 || index >= lessons.length) { location.hash = 'course'; return; }
  state.lesson = index;
  const lesson = lessons[index], key = `lesson-${index}`;
  const answers = JSON.parse(localStorage.getItem('practice-work') || '{}');
  const steps = JSON.parse(localStorage.getItem('practice-steps') || '{}');
  const checked = steps[key] || [];
  app.innerHTML = `<p class="eyebrow">Интерактивная практика · урок ${String(index + 1).padStart(2, '0')}</p>
    <h1 class="hero-title">${esc(lesson.title)}</h1><p class="subtle">${esc(lesson.goal)}</p>
    <section class="panel practice-window"><div class="panel-head">Рабочее окно заданий <span class="topic">${lesson.tasks.length} шага</span></div>
    <div class="description"><p>Выполняйте шаги по очереди. В поле можно писать код, план, схему или заметки. Черновик и отметки шагов сохраняются в этом браузере.</p>
    <ol class="practice-steps">${lesson.tasks.map((task, i) => `<li><label class="step-label"><input type="checkbox" data-step="${i}" ${checked.includes(i) ? 'checked' : ''}><span>${esc(task)}</span></label></li>`).join('')}</ol>
    <label class="editor-label" for="practice-answer">Ваше решение и заметки</label><textarea class="practice-editor" id="practice-answer" placeholder="Опишите решение, напишите код или зафиксируйте вопросы…">${esc(answers[key] || '')}</textarea>
    <div class="practice-controls"><span class="subtle" id="save-status">Черновик сохранён автоматически</span><button class="button" id="clear-answer">Очистить черновик</button></div>
    <div class="branch"><b>Ответвление по уровню</b><p>${esc(lesson.branch)}</p></div><div class="mini-project"><b>Мини-проект урока</b><p>${esc(lesson.mini)}</p></div>
    <div class="lesson-actions"><a class="button" href="#course">← Вернуться к уроку</a><button class="button button-primary" id="finish-practice">Завершить практику</button></div></div></section>`;
  const field = document.querySelector('#practice-answer');
  field.addEventListener('input', () => { const data = JSON.parse(localStorage.getItem('practice-work') || '{}'); data[key] = field.value; localStorage.setItem('practice-work', JSON.stringify(data)); document.querySelector('#save-status').textContent = 'Черновик сохранён'; });
  document.querySelectorAll('[data-step]').forEach(box => box.onchange = () => { const data = JSON.parse(localStorage.getItem('practice-steps') || '{}'), current = data[key] || [], step = Number(box.dataset.step); data[key] = box.checked ? [...new Set([...current, step])] : current.filter(value => value !== step); localStorage.setItem('practice-steps', JSON.stringify(data)); });
  document.querySelector('#clear-answer').onclick = () => { field.value = ''; field.dispatchEvent(new Event('input')); };
  document.querySelector('#finish-practice').onclick = () => { const done = JSON.parse(localStorage.getItem('lessons') || '[]'); if (!done.includes(index)) done.push(index); localStorage.setItem('lessons', JSON.stringify(done)); location.hash = 'course'; };
};
