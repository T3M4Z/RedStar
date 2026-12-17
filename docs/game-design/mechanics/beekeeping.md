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
