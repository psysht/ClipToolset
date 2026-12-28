using System;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

internal static class UsageGuide
{
    internal const string IllustratedGuideUrl = "https://github.com/psysht/ClipToolset/blob/main/docs/USER_GUIDE.md";

    internal static void OpenIllustrated(IWin32Window owner)
    {
        string local = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "docs", "USER_GUIDE.html");
        try { Process.Start(new ProcessStartInfo { FileName = File.Exists(local) ? local : IllustratedGuideUrl, UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show(owner, "Не удалось открыть руководство: " + ex.Message, "ClipToolset"); }
    }

    internal static void Show(IWin32Window owner, string historyKey, string captureKey)
    {
        string text = "История и избранное\r\n" +
            historyKey + " открывает панель истории (рядом с указателем мыши или текстовым курсором — задаётся в настройках). Начните печатать для мгновенной фильтрации по тексту, названию шаблона и распознанному тексту снимков. Под строкой поиска расположены быстрые фильтры типов: «Все», «Текст», «Снимки», «Файлы» (переключаются мышью или сочетаниями Alt+1 … Alt+4). По умолчанию одиночный щелчок сразу вставляет запись в предыдущее окно (как в Win+V); в настройках можно переключить одиночный щелчок на копирование без закрытия панели.\r\n\r\n" +
            "Полезные клавиши в панели истории:\r\n" +
            "• Enter — вставить выбранную запись, Shift+Enter — вставить только текст без форматирования.\r\n" +
            "• Ctrl+1 … Ctrl+9 — мгновенно вставить одну из первых 9 записей списка.\r\n" +
            "• Alt+1 … Alt+4 — отфильтровать Все / Текст / Снимки / Файлы.\r\n" +
            "• Пробел (при пустом поиске) или Ctrl+Пробел — открыть крупное окно предпросмотра снимка или длинного текста.\r\n" +
            "• Ctrl+D — закрепить запись в избранном или изменить шаблон.\r\n" +
            "• Ctrl+E или значок карандаша на карточке снимка — открыть снимок в редакторе.\r\n" +
            "• Delete (при пустом поиске) или Ctrl+Delete — удалить выбранную запись.\r\n" +
            "• Ctrl+Tab / Ctrl+Shift+Tab — переключение вкладок «Буфер обмена», «Избранное», «Эмодзи».\r\n" +
            "• Кнопка с булавкой в верхней панели удерживает окно поверх всех программ (без неё панель автоматически скрывается при переходе в другое окно).\r\n\r\n" +
            "Пароли и приватность\r\n" +
            "Записи с системной пометкой «не сохранять в истории» (например, из менеджеров паролей) по умолчанию маскируются точками (••••••••). Нажмите на значок глаза на карточке, чтобы временно показать текст. В настройках можно задать ускоренное автоудаление паролей (через 5, 15, 60 минут или 8 часов) либо полностью отключить их сохранение.\r\n\r\n" +
            "Эмодзи\r\n" +
            "На вкладке «Эмодзи» символы отображаются компактной сеткой, а недавно использованные эмодзи автоматически поднимаются в начало. Ищите по русскому или английскому слову (например, «галочка», «огонь», «bug»).\r\n\r\n" +
            "Съёмка экрана\r\n" +
            captureKey + " открывает экран захвата (в настройках можно назначить PrintScreen или F1–F12). Доступны режимы «Область» (1/R), «Окно» (2/W) и «Весь экран» (3/F). Рядом с курсором отображаются точный размер области в пикселях и 4-кратная лупа с HEX-кодом цвета (клавиша M скрывает/показывает лупу, стрелки сдвигают прицел на 1 пиксель). Правая кнопка мыши или Esc отменяет выделение. При съёмке с таймером (3, 5 или 10 с) в углу экрана виден неперехватывающий клики индикатор отсчёта.\r\n\r\n" +
            "Редактор снимков и разметка\r\n" +
            "Инструменты переключаются мышью или клавишами: Выбор (V), Стрелка (A), Шаг (N), Перо (P), Рамка (R, с Shift — квадрат), Маркер (H), Текст (T), Размытие/мозаика (B), Ластик (E), Обрезка (C).\r\n" +
            "• Инструмент «Выбор» (V) позволяет перетаскивать пометки, тянуть за узловые маркеры концов стрелки и углов рамки/размытия, менять цвет/толщину/фон текста или удалять пометку клавишей Delete.\r\n" +
            "• Инструмент «Текст» (T) открывает поле ввода прямо поверх снимка: Enter — нанести надпись, Shift+Enter — перенос строки, Esc — отмена. Двойной щелчок по готовой надписи открывает её для редактирования. Кнопка «Фон текста» включает контрастную цветную плашку под надписью.\r\n" +
            "• Инструмент «Размытие» (B) скрывает пароли, адреса и личные данные мозаикой.\r\n" +
            "• Масштаб: Ctrl + колесо мыши увеличивает снимок к курсору, Ctrl+0 вписывает в окно, Пробел + левая кнопка (или средняя кнопка мыши) перемещает холст.\r\n" +
            "• Ctrl+O открывает изображение с диска, Ctrl+V вставляет картинку из буфера обмена, также поддерживается перетаскивание файла в окно редактора.\r\n" +
            "• Ctrl+C копирует готовый снимок и возвращает фокус в прежнее окно, Ctrl+S сохраняет в PNG или JPEG (качество 95/85/60), Ctrl+P печатает. При закрытии окна с несохранёнными пометками редактор предложит скопировать результат.\r\n\r\n" +
            "Распознавание текста (OCR)\r\n" +
            "Нажмите «Распознать текст» (Ctrl+R) в редакторе и выделите фрагмент. Высоту панели OCR можно менять перетаскиванием разделителя. Доступны встроенный Windows OCR и Tesseract (Рус + Eng и English). Включённая опция «Уточнять 0 и коды» автоматически заменяет ошибочно распознанные буквы О/O на цифру 0 в числах, датах, времени, IP-адресах, версиях, суммах, номерах и кодах 0x, не затрагивая обычные слова. Если нужно принудительно заменить О → 0 в произвольном артикуле или серийном номере, выделите фрагмент в поле результата и нажмите кнопку «О → 0» (или Ctrl+0). Нажмите Ctrl+Enter в поле распознанного текста, чтобы сразу скопировать его и вернуться в рабочее окно.";

        using (var form = new Form {
            Text = "Как пользоваться ClipToolset",
            AutoScaleMode = AutoScaleMode.Dpi,
            ClientSize = new Size(640, 530),
            MinimumSize = new Size(460, 360),
            StartPosition = owner == null ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent,
            MinimizeBox = false,
            Padding = new Padding(14)
        })
        using (var body = new TextBox {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, Text = text,
            ScrollBars = ScrollBars.Vertical, BackColor = UiTheme.Canvas, ForeColor = UiTheme.Ink,
            BorderStyle = BorderStyle.FixedSingle
        })
        {
            var footer = new Panel { Dock = DockStyle.Bottom, Height = 42, Padding = new Padding(0, 10, 0, 0) };
            var close = new Button { Dock = DockStyle.Right, Width = 120, Text = "Закрыть", DialogResult = DialogResult.OK };
            var illustrated = new Button { Dock = DockStyle.Left, Width = 240, Text = "Руководство со скриншотами…" };
            UiTheme.Window(form);
            UiTheme.ActionButton(close);
            UiTheme.SecondaryButton(illustrated);
            illustrated.Click += delegate { OpenIllustrated(form); };
            footer.Controls.Add(close);
            footer.Controls.Add(illustrated);
            form.Controls.Add(body);
            form.Controls.Add(footer);
            form.AcceptButton = close;
            form.CancelButton = close;
            body.Select(0, 0);
            if (owner != null) form.ShowDialog(owner);
            else form.ShowDialog();
        }
    }
}
