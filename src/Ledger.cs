using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Serialization;

namespace MiniDiplom
{
    public sealed class Entry
    {
        public DateTime Date { get; set; }
        public string Document { get; set; }
        public string Memo { get; set; }
        public string Debit { get; set; }
        public string Credit { get; set; }
        public decimal Amount { get; set; }
        [XmlIgnore] public string When { get { return Date.ToString("dd.MM.yyyy"); } }
        [XmlIgnore] public string Sum { get { return Ledger.Money(Amount); } }

        public void Validate()
        {
            if (Date.Year < 1900 || Date.TimeOfDay != TimeSpan.Zero)
                throw new ArgumentException("Укажите дату начиная с 1900 года.");
            Document = (Document ?? "").Trim();
            Memo = (Memo ?? "").Trim();
            if (Document.Length == 0 || Document.Length > 24)
                throw new ArgumentException("Укажите номер документа длиной до 24 знаков.");
            if (Memo.Length == 0 || Memo.Length > 120)
                throw new ArgumentException("Введите содержание операции длиной до 120 знаков.");
            if (String.IsNullOrEmpty(Debit) || String.IsNullOrEmpty(Credit) ||
                !Ledger.Accounts.ContainsKey(Debit) || !Ledger.Accounts.ContainsKey(Credit))
                throw new ArgumentException("Выберите оба счёта из списка.");
            if (Debit == Credit) throw new ArgumentException("В учебной модели счета дебета и кредита должны различаться.");
            if (Amount <= 0 || Amount > Ledger.MaxSum || decimal.Round(Amount, 2) != Amount)
                throw new ArgumentException("Укажите сумму от 0,01 до 999 999 999,99 ₽.");
        }
    }

    public sealed class Row
    {
        public string Code { get; set; }
        public string Title { get; set; }
        public decimal Opening, Dr, Cr;
        public decimal Closing { get { return Opening + Dr - Cr; } }
        public decimal[] Values { get { return new[] { Math.Max(Opening, 0), Math.Max(-Opening, 0),
            Dr, Cr, Math.Max(Closing, 0), Math.Max(-Closing, 0) }; } }
        public string[] Cells { get { return Values.Select(v => v == 0 ? "–" : Ledger.Money(v)).ToArray(); } }
    }

    public static class Ledger
    {
        public static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");
        public const decimal MaxSum = 999999999.99m;
        public static readonly SortedDictionary<string, string> Accounts = new SortedDictionary<string, string> {
            {"10","Материалы"}, {"20","Основное производство"}, {"26","Общехозяйственные расходы"},
            {"41","Товары"}, {"50","Касса"}, {"51","Расчётный счёт"}, {"60","Поставщики"},
            {"62","Покупатели"}, {"66","Краткосрочные кредиты"}, {"70","Оплата труда"},
            {"71","Подотчётные лица"}, {"75","Учредители"}, {"80","Уставный капитал"}, {"90","Продажи"}
        };
        public static readonly string[][] Templates = {
            new[]{"Своя проводка", "", ""},
            new[]{"Поступление материалов","10","60"},
            new[]{"Оплата поставщику","60","51"},
            new[]{"Получение наличных с расчётного счёта","50","51"},
            new[]{"Выдача денег под отчёт","71","50"},
            new[]{"Оплата от покупателя","51","62"},
            new[]{"Передача материалов в производство","20","10"},
            new[]{"Взнос учредителя на расчётный счёт","51","75"}
        };

        public static List<Entry> Demo()
        {
            return new List<Entry> {
                Make(1,"УСТ-01","Регистрация уставного капитала","75","80",100000m),
                Make(2,"БВ-01","Взнос учредителя на расчётный счёт","51","75",100000m),
                Make(3,"НК-12","Поступление материалов","10","60",36000m),
                Make(4,"ПП-07","Частичная оплата поставщику","60","51",20000m),
                Make(5,"ПКО-03","Получение наличных с расчётного счёта","50","51",10000m),
                Make(6,"РКО-09","Выдача денег под отчёт","71","50",3500m)
            };
        }

        private static Entry Make(int day, string doc, string memo, string d, string c, decimal value)
        {
            return new Entry {Date=new DateTime(2026,12,day), Document=doc, Memo=memo, Debit=d, Credit=c, Amount=value};
        }
        public static string Money(decimal value) { return value.ToString("N2", Ru); }

        public static decimal ParseAmount(string input)
        {
            string s = (input ?? "").Trim().Replace('\u00a0',' ').Replace('\u202f',' ');
            if (!Regex.IsMatch(s, @"^(?:[0-9]{1,9}|[0-9]{1,3}(?: [0-9]{3}){1,2})(?:[.,][0-9]{1,2})?$"))
                throw new ArgumentException("Введите сумму, например 12 500,50. Допустимо до двух знаков после запятой.");
            decimal v = decimal.Parse(s.Replace(" ", "").Replace(',', '.'), CultureInfo.InvariantCulture);
            if (v <= 0 || v > MaxSum) throw new ArgumentException("Сумма должна быть от 0,01 до 999 999 999,99 ₽.");
            return v;
        }

        public static List<Entry> Select(IEnumerable<Entry> data, DateTime from, DateTime to, string account, string query)
        {
            if (from > to) throw new ArgumentException("Дата начала позже даты окончания.");
            string q = (query ?? "").Trim();
            return data.Where(e => e.Date >= from && e.Date <= to &&
                (String.IsNullOrEmpty(account) || e.Debit == account || e.Credit == account) &&
                (e.Document + " " + e.Memo).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderByDescending(e => e.Date).ToList();
        }

        // Сальдо храним со знаком. Положительное значение соответствует дебету.
        public static List<Row> Trial(IEnumerable<Entry> all, DateTime from, DateTime to)
        {
            if (from > to) throw new ArgumentException("Дата начала позже даты окончания.");
            var rows = Accounts.ToDictionary(p => p.Key, p => new Row {Code=p.Key, Title=p.Key+"  "+p.Value});
            foreach (Entry e in all.Where(e => e.Date <= to))
            {
                Row d = rows[e.Debit], c = rows[e.Credit];
                if (e.Date < from) { d.Opening += e.Amount; c.Opening -= e.Amount; }
                else { d.Dr += e.Amount; c.Cr += e.Amount; }
            }
            return rows.Values.Where(r => r.Opening != 0 || r.Dr != 0 || r.Cr != 0)
                              .OrderBy(r => r.Code).ToList();
        }
        public static decimal[] Totals(IEnumerable<Row> rows)
        {
            var sums = new decimal[6];
            foreach (var r in rows) {
                var v = r.Values;
                for (int i = 0; i < 6; i++) sums[i] += v[i];
            }
            return sums;
        }
    }

    public static class Storage
    {
        public static List<Entry> Read(string path, bool demo)
        {
            if (!File.Exists(path)) return demo ? Ledger.Demo() : new List<Entry>();
            using (var reader = XmlReader.Create(path, new XmlReaderSettings {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
            {
                var data = (List<Entry>)new XmlSerializer(typeof(List<Entry>)).Deserialize(reader);
                foreach (var entry in data) entry.Validate();
                return data;
            }
        }
        public static void Save(string path, List<Entry> data)
        {
            foreach (var entry in data) entry.Validate();
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                using (var f = File.Create(tmp)) new XmlSerializer(typeof(List<Entry>)).Serialize(f, data);
                if (File.Exists(path)) File.Replace(tmp, path, path + ".bak");
                else File.Move(tmp, path);
            } finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }

        // Текстовые поля экранируются, включая формулы при открытии в табличном редакторе.
        private static string Quote(string s)
        {
            if (Regex.IsMatch(s, @"^\s*[=+\-@]")) s = "'" + s;
            return "\"" + s.Replace("\"","\"\"") + "\"";
        }
        private static string Num(decimal v) { return v.ToString("F2", Ledger.Ru); }
        public static string JournalCsv(IEnumerable<Entry> entries)
        {
            var sb = new StringBuilder("Дата;Документ;Содержание;Дебет;Кредит;Сумма, руб.\r\n");
            foreach (Entry e in entries)
                sb.AppendLine(String.Join(";", e.When, Quote(e.Document), Quote(e.Memo), e.Debit, e.Credit, Num(e.Amount)));
            return sb.ToString();
        }
        public static string TrialCsv(List<Row> rows, DateTime from, DateTime to)
        {
            var sb = new StringBuilder("Счёт;Наименование;Начало Дт;Начало Кт;Оборот Дт;Оборот Кт;Конец Дт;Конец Кт;С даты;По дату\r\n");
            string range = ";" + from.ToString("dd.MM.yyyy") + ";" + to.ToString("dd.MM.yyyy");
            foreach (Row r in rows)
                sb.AppendLine(r.Code + ";" + Quote(Ledger.Accounts[r.Code]) + ";" + String.Join(";",r.Values.Select(Num)) + range);
            sb.AppendLine("Итого;;" + String.Join(";", Ledger.Totals(rows).Select(Num)) + range);
            return sb.ToString();
        }
    }
}
