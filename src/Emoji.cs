using System;
using System.Collections.Generic;

internal sealed class Emoji
{
    internal readonly string Symbol, Description;
    readonly string keywords;

    Emoji(string row)
    {
        var fields = row.Split('|');
        Symbol = fields[0];
        Description = fields[1];
        keywords = row;
    }

    public override string ToString() { return Symbol + "   " + Description; }

    internal static List<Emoji> Search(string query, string recentCsv = null)
    {
        string trimmed = (query ?? "").Trim();
        var results = new List<Emoji>();
        var added = new HashSet<string>(StringComparer.Ordinal);

        if (trimmed.Length == 0 && !string.IsNullOrEmpty(recentCsv))
        {
            foreach (string sym in recentCsv.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                Emoji match = FindBySymbol(sym);
                if (match != null && added.Add(match.Symbol))
                    results.Add(match);
            }
        }

        foreach (var item in Catalog)
        {
            if (trimmed.Length == 0 || item.keywords.IndexOf(trimmed, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (added.Add(item.Symbol)) results.Add(item);
            }
        }
        return results;
    }

    internal static string RecordRecent(string currentCsv, string symbol, int maxCount = 14)
    {
        if (string.IsNullOrEmpty(symbol)) return currentCsv ?? "";
        var list = new List<string> { symbol };
        if (!string.IsNullOrEmpty(currentCsv))
        {
            foreach (string existing in currentCsv.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (existing != symbol && !list.Contains(existing))
                {
                    list.Add(existing);
                    if (list.Count >= maxCount) break;
                }
            }
        }
        return string.Join(",", list.ToArray());
    }

    static Emoji FindBySymbol(string symbol)
    {
        for (int i = 0; i < Catalog.Length; i++)
            if (Catalog[i].Symbol == symbol) return Catalog[i];
        return null;
    }

    static readonly Emoji[] Catalog = Array.ConvertAll(new[] {
        "✅|Готово|галочка выполнено done check ok",
        "❌|Ошибка|крестик нет отмена error cross no",
        "⚠️|Внимание|предупреждение warning alert",
        "👍|Палец вверх|да согласен хорошо like thumbs up",
        "👎|Палец вниз|нет dislike thumbs down",
        "👌|Всё в порядке|хорошо ок ok",
        "🙏|Спасибо|пожалуйста благодарю thanks please",
        "🔥|Огонь|срочно круто горячо fire hot",
        "💡|Идея|лампа совет подсказка idea tip",
        "📌|Закреплено|булавка важно pin",
        "🚀|Запуск|ракета релиз старт rocket launch",
        "🐞|Ошибка в программе|баг жук bug issue",
        "🔧|Настройка|исправление ремонт инструмент wrench fix",
        "🔍|Поиск|лупа проверить найти search inspect",
        "📎|Скрепка|вложение файл attachment",
        "📁|Папка|файлы каталог folder",
        "📄|Документ|файл страница текста doc file",
        "📊|График|отчёт статистика chart stats",
        "📅|Календарь|дата срок дедлайн calendar date",
        "⏳|Ожидание|таймер в работе песочные часы wait pending",
        "⏰|Будильник|время напоминание срочно alarm time",
        "🔒|Замок|закрыто безопасность пароль lock secure",
        "🔑|Ключ|доступ токен авторизация key access",
        "💬|Сообщение|комментарий чат обсуждение chat comment",
        "📣|Объявление|новость внимание рупор announce",
        "🎯|Цель|задача точно в цель target goal",
        "⭐|Звезда|избранное важное рейтинг star favorite",
        "✨|Искры|новое улучшение блеск sparkles new",
        "🎉|Поздравление|праздник ура релиз party celebrate",
        "👏|Аплодисменты|браво молодец отлично clap bravo",
        "🤝|Рукопожатие|договорились сделка handshake deal",
        "👋|Приветствие|привет пока wave hello bye",
        "👀|Глаза|смотрю проверяю ревью eyes review",
        "😀|Улыбка|радость smile happy",
        "😊|Довольная улыбка|приятно радость smile",
        "😂|Смех до слёз|смешно хаха laugh tears",
        "😉|Подмигивание|шутка намёк wink",
        "😍|Восторг|супер нравится любовь love",
        "😎|В очках|круто уверенно cool",
        "🤔|Размышление|думаю вопрос хм thinking",
        "😮|Удивление|ого вау wow surprised",
        "😬|Неловко|ой упс grimace oops",
        "😅|Нервная улыбка|фух пронесло sweat smile",
        "😢|Грусть|жаль печаль слёзы sad cry",
        "😴|Сон|устал поздно sleep tired",
        "🥳|Праздник|день рождения ура party",
        "🤗|Объятие|поддержка рад hug",
        "❤️|Сердце|любовь спасибо heart love",
        "💯|Сто процентов|полностью согласен идеально 100",
        "❓|Вопрос|непонятно уточнить question",
        "❗|Важно|восклицание внимание important",
        "➕|Плюс|добавить ещё plus add",
        "➖|Минус|убрать удалить minus remove",
        "➡️|Стрелка вправо|далее переход next arrow right",
        "⬅️|Стрелка влево|назад возврат back arrow left",
        "🔄|Обновить|повтор синхронизация refresh sync",
        "💻|Ноутбук|компьютер работа код computer laptop",
        "🖥️|Монитор|экран рабочий стол screen desktop",
        "📷|Камера|снимок скриншот фото camera photo",
        "📞|Телефон|звонок созвон связь phone call",
        "✉️|Письмо|почта email mail",
        "📝|Заметка|список запись редактировать note memo",
        "🗑️|Корзина|удалить мусор trash delete",
        "☕|Кофе|перерыв обед пауза coffee break"
    }, row => new Emoji(row));
}
