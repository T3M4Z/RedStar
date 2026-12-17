# Пчеловодство

[Реестр](../README.md) · [Изменения stable относительно master](https://github.com/T3M4Z/RedStar/compare/master...beekeeping/stable)

17.12.2026 · Обзор [beekeeping/stable, 6c93b74](https://github.com/T3M4Z/RedStar/tree/6c93b74b460a4516d4cad9be469202d8c173b7f3). Это отдельная линия разработки вне [автономной очереди](../../development/gameplay-queue.md).

## Игровой цикл в коде

Игрок осматривает улей, матку или пчелу анализатором, оценивает состояние семьи и следит за вылетами сборщиц. Улей учитывает нектар, а пчёлы физически перемещаются по станции. Потеря сборщицы уменьшает численность семьи. Расположение улья и доступность маршрутов влияют на риск.

- [ApiaryAnalyzerSystem](https://github.com/T3M4Z/RedStar/blob/6c93b74b460a4516d4cad9be469202d8c173b7f3/Content.Server/_RedStar/Beekeeping/Systems/ApiaryAnalyzerSystem.cs) формирует показания анализатора.
- [BeeErrandSystem](https://github.com/T3M4Z/RedStar/blob/6c93b74b460a4516d4cad9be469202d8c173b7f3/Content.Server/_RedStar/Beekeeping/Systems/BeeErrandSystem.cs) задаёт цели вылетов и возвращение.
- [Набор тестов](https://github.com/T3M4Z/RedStar/tree/6c93b74b460a4516d4cad9be469202d8c173b7f3/Content.IntegrationTests/Tests/_RedStar/Beekeeping) охватывает в том числе поведение сборщиц, признаки и вентиляцию.

## Что требует сверки

Есть также [integration](https://github.com/T3M4Z/RedStar/tree/beekeeping/integration) и [ci](https://github.com/T3M4Z/RedStar/tree/beekeeping/ci). Название stable само по себе не подтверждает выпуск. На дату сверки для её текущей ревизии не найден результат Actions. Отдельный PR и утверждённая карточка исходной концепции не обнаружены.

Перед переносом сравнить ветки, уточнить целевой набор изменений и источник концепции. Для игры проверить, как пасечник узнаёт о потере сборщицы и может ли по показаниям анализатора отличить её от задержки на маршруте. Результат записать по [шаблону](../playtests/template.md).

## Условия приёмки · BEE

Сводка для планирования. Показатели, нагрузка и расширения требуют проверки.

| Параметр | Описание |
| --- | --- |
| Название и ID | Промышленное пчеловодство · BEE |
| Статус | In Progress · P1 · L · этап 0 |
| Концепция | Ботаник прогнозирует сбор, снабжение выбирает размер партии |
| Игровая проблема и цель | Связать здоровье семьи с надёжностью поставок |
| Цикл | осмотреть семью → выбрать маршрут → собрать соты → сдать заказ |
| Профессии и отделы | Ботаника, снабжение |
| Взаимодействие | Ботаник прогнозирует сбор, снабжение выбирает размер партии. При малом составе начните с шага «осмотреть семью». Если партнёр нужен для подтверждения, разрешить остановку без штрафа. |
| Предметы | улей, анализатор, лотки |
| Прогрессия | От пробного сбора до крупной партии |
| Риск и награда | Гибель сборщиц уменьшает выход, короткий путь бережёт семью |
| Ограничения | Проверять происхождение товара и однократность сдачи |
| Показатель баланса | потери сборщиц на партию |
| Интеграция SS14 | ApiaryAnalyzerSystem и BountyHoneycomb |
| ECS и проверка реализации | сопоставить BeeErrandSystem и фактическую приёмку груза |
| Производительность | сравнить обход общей сети насосов при нескольких ульях |
| Зависимости | выбор SHA stable или integration |
| MVP | одна поставка с проверкой матки |
| Расширение | протокол селекции |
| Критерий готовности | Недоступный лоток исключён, повторная сдача отклонена |
| Связи | [#7](https://github.com/T3M4Z/RedStar/issues/7) · [Задачи](../backlog.md#bee) · [PR #1](https://github.com/T3M4Z/RedStar/pull/1) · [#3](https://github.com/T3M4Z/RedStar/issues/3) |

## Что уже есть в master

На [e480aaed](https://github.com/T3M4Z/RedStar/tree/e480aaed78e2a1523c0e53fc65ffe3fc794c5248) есть [анализатор](https://github.com/T3M4Z/RedStar/blob/e480aaed78e2a1523c0e53fc65ffe3fc794c5248/Content.Server/_RedStar/Beekeeping/Systems/ApiaryAnalyzerSystem.cs) и [заказы на соты и воск](https://github.com/T3M4Z/RedStar/blob/e480aaed78e2a1523c0e53fc65ffe3fc794c5248/Resources/Prototypes/_RedStar/Catalog/Bounties/bounties.yml). BountyHoneycomb требует 10 сот, крупный вариант — 20. Начать с проверки текущей приёмки.

| Сравнение | Разница на момент сверки | Решение |
|---|---|---|
| [master → integration](https://github.com/T3M4Z/RedStar/compare/master...beekeeping/integration) | +125 коммитов до c7de5ed3 | Зафиксировать базу сравнения |
| [integration → stable](https://github.com/T3M4Z/RedStar/compare/beekeeping/integration...beekeeping/stable) | +9 до 6c93b74b, включая UI анализатора и тесты | Кандидат на проверку после [#21](https://github.com/T3M4Z/RedStar/issues/21) |
| [stable → ci](https://github.com/T3M4Z/RedStar/compare/beekeeping/stable...beekeeping/ci) | +1 до b031c453, только workflow | Проверять SHA исходников в логе |

[Сценарий поставки](../playtests/beekeeping.md)
