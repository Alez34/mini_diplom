using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Input;
using Microsoft.Win32;

namespace MiniDiplom
{
    public static class Program
    {
        [STAThread]
        public static int Main()
        {
            Thread.CurrentThread.CurrentCulture = Ledger.Ru;
            using (var guard = new Mutex(false, @"Local\MiniDiplom_Ledger_v1")) {
                try {
                    if (!guard.WaitOne(0)) {
                        MessageBox.Show("Программа уже открыта. Перейдите к окну «Проводка»."); return 0;
                    }
                } catch (AbandonedMutexException) {}
                try {
                    var app = new Application();
                    var shell = new Shell(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiniDiplom"));
                    return app.Run(shell.View);
                } catch (Exception ex) {
                    MessageBox.Show(ex.Message, "Не удалось открыть программу", MessageBoxButton.OK, MessageBoxImage.Error);
                    return 1;
                } finally { guard.ReleaseMutex(); }
            }
        }
    }

    public sealed class Shell
    {
        public readonly Window View;
        readonly string folder;
        List<Entry> data, visible;
        List<Row> rows;
        DateTime from, to;
        bool trial, demo, busy;
        T Get<T>(string name) where T:class { return (T)View.FindName(name); }
        Button Btn(string name) { return Get<Button>(name); }
        TextBlock Txt(string name) { return Get<TextBlock>(name); }
        DatePicker Start { get { return Get<DatePicker>("StartDate"); } }
        DatePicker End { get { return Get<DatePicker>("EndDate"); } }
        DataGrid Journal { get { return Get<DataGrid>("Journal"); } }
        DataGrid Trial { get { return Get<DataGrid>("Trial"); } }
        ComboBox Account { get { return Get<ComboBox>("Account"); } }
        TextBox Query { get { return Get<TextBox>("Query"); } }
        string FileName(bool example) { return Path.Combine(folder, example ? "demo.xml" : "journal.xml"); }
        static Brush Paint(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }
        static Window Load(string name)
        {
            using (var file = typeof(Shell).Assembly.GetManifestResourceStream(name))
                return (Window)XamlReader.Load(file);
        }
        public Shell(string root)
        {
            folder = root;
            View = Load("Main.xaml");
            Application.Current.Resources = View.Resources;
            View.Width = Math.Min(View.Width, SystemParameters.WorkArea.Width);
            View.Height = Math.Min(View.Height, SystemParameters.WorkArea.Height);
            if (SystemParameters.WorkArea.Width < View.MinWidth || SystemParameters.WorkArea.Height < View.MinHeight) {
                View.MinWidth = 0; View.MinHeight = 0;
                var host = (FrameworkElement)View.Content;
                host.Width = 1060; host.Height = 670;
                View.Content = null;
                View.Content = new Viewbox { Child=host, Stretch=Stretch.Uniform };
            }
            Column(Journal,"Дата","When",112);
            Column(Journal,"Документ","Document",120);
            Column(Journal,"Содержание операции","Memo",0, false,210);
            Column(Journal,"Дт","Debit",55);
            Column(Journal,"Кт","Credit",55);
            Column(Journal,"Сумма, ₽","Sum",165,true);
            Column(Trial,"Счёт","Title",0,false,172);
            var labels = new[] {"Начало\nДт","Начало\nКт","Оборот\nДт","Оборот\nКт","Конец\nДт","Конец\nКт"};
            for(int i=0;i<6;i++) Column(Trial,labels[i],"Cells["+i+"]",119,true);
            Account.Items.Add("Все счета");
            foreach (var p in Ledger.Accounts) Account.Items.Add(p.Key+"   "+p.Value);
            Btn("JournalBtn").Click += (s,e) => SetTab(false);
            Btn("TrialBtn").Click += (s,e) => SetTab(true);
            Btn("Reset").Click += (s,e) => Reset();
            Btn("DemoBtn").Click += (s,e) => Switch(true);
            Btn("OwnBtn").Click += (s,e) => Switch(false);
            Btn("NewEntry").Click += (s,e) => Edit(null);
            Btn("Edit").Click += (s,e) => Edit(Journal.SelectedItem as Entry);
            Btn("Delete").Click += (s,e) => Delete();
            Btn("Export").Click += (s,e) => Export();
            Btn("Restore").Click += (s,e) => {
                if (demo && Confirm("Заменить изменения в учебном примере шестью исходными проводками?\nРаздел «Мои операции» останется без изменений.") && Commit(Ledger.Demo())) {
                    Reset(); Txt("Status").Text="Учебный пример восстановлен.";
                }
            };
            Journal.SelectionChanged += (s,e) => SelectRow();
            Journal.MouseDoubleClick += (s,e) => {
                if (Journal.SelectedItem != null && ItemsControl.ContainerFromElement(Journal, e.OriginalSource as DependencyObject) is DataGridRow)
                    Edit((Entry)Journal.SelectedItem);
            };
            Start.SelectedDateChanged += (s,e) => Refresh();
            End.SelectedDateChanged += (s,e) => Refresh();
            Account.SelectionChanged += (s,e) => Refresh();
            Query.TextChanged += (s,e) => Refresh();
            View.PreviewKeyDown += (s,e) => {
                if (e.Key==Key.N && Keyboard.Modifiers==ModifierKeys.Control) { e.Handled=true; Edit(null); }
            };
            bool first = !File.Exists(Path.Combine(folder,"own.mode"));
            if (!Switch(first) && !Switch(!first)) throw new IOException("Проверьте файлы данных в " + folder);
        }

        static void Column(DataGrid grid,string title,string key,int width,bool right=false,int min=45)
        {
            var style = new Style(typeof(TextBlock));
            style.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center));
            style.Setters.Add(new Setter(FrameworkElement.MarginProperty,new Thickness(12,0,12,0)));
            style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));
            style.Setters.Add(new Setter(FrameworkElement.ToolTipProperty,new Binding(key)));
            if (right) {
                style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty,TextAlignment.Right));
                style.Setters.Add(new Setter(TextBlock.FontWeightProperty,FontWeights.SemiBold));
            }
            var c = new DataGridTextColumn { Header=title, Binding=new Binding(key), ElementStyle=style, MinWidth=min,
                Width=width==0 ? new DataGridLength(1,DataGridLengthUnitType.Star) : new DataGridLength(width) };
            if (right) {
                var h = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader),
                    (Style)grid.FindResource(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader)));
                h.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Right));
                h.Setters.Add(new Setter(TextBlock.TextAlignmentProperty,TextAlignment.Right));
                c.HeaderStyle = h;
            }
            grid.Columns.Add(c);
        }
        bool Confirm(string text)
        {
            return MessageBox.Show(View,text,"Подтверждение",MessageBoxButton.YesNo,MessageBoxImage.Question,
                MessageBoxResult.No)==MessageBoxResult.Yes;
        }
        void Error(string text) { MessageBox.Show(View,text,"Проводка",MessageBoxButton.OK,MessageBoxImage.Error); }
        bool Switch(bool example)
        {
            try {
                var loaded = Storage.Read(FileName(example),example);
                Directory.CreateDirectory(folder);
                var mark = Path.Combine(folder,"own.mode");
                if (example) File.Delete(mark); else File.WriteAllText(mark,"1");
                data=loaded; demo=example;
            } catch(Exception ex) {
                Error("Невозможно открыть базу. Файл сохранён без изменений.\n"+FileName(example)+"\n"+ex.Message); return false;
            }
            Btn("Restore").Visibility = demo ? Visibility.Visible : Visibility.Hidden;
            Reset(); SetTab(trial); return true;
        }
        bool Commit(List<Entry> proposed)
        {
            try { Storage.Save(FileName(demo),proposed); data=proposed; return true; }
            catch(Exception ex) { Error("Изменения не сохранены.\n"+ex.Message); return false; }
        }
        void Reset()
        {
            busy = true;
            var date = data.Count==0 ? DateTime.Today : data.Min(e=>e.Date);
            var last = data.Count==0 ? date : data.Max(e=>e.Date);
            Start.SelectedDate=new DateTime(date.Year,date.Month,1);
            End.SelectedDate=new DateTime(last.Year,last.Month,DateTime.DaysInMonth(last.Year,last.Month));
            Query.Clear(); Account.SelectedIndex=0;
            busy=false; Refresh();
        }
        void Nav(string name,bool selected)
        {
            Btn(name).Background=Paint(selected?"#245368":"Transparent");
            Btn(name).Foreground=Paint(selected?"#94EACB":"#E1EDF5");
        }
        void SetTab(bool mode)
        {
            trial=mode;
            Nav("TrialBtn",trial); Nav("JournalBtn",!trial); Nav("DemoBtn",demo); Nav("OwnBtn",!demo);
            Txt("Heading").Text=trial ? "Оборотно-сальдовая ведомость" : "Журнал проводок";
            Txt("Heading").FontSize=trial ? 23 : 26;
            Txt("Subheading").Text=(demo?"Учебный пример":"Мои операции")+(trial?"    /    Суммы в рублях":"    /    Двойная запись");
            foreach (var key in new[]{"AccountGroup","SearchGroup","Journal","Actions","NewEntry"})
                Get<UIElement>(key).Visibility=trial ? Visibility.Collapsed : Visibility.Visible;
            Trial.Visibility=Txt("TrialInfo").Visibility=trial ? Visibility.Visible : Visibility.Collapsed;
            Refresh();
        }
        void SelectRow() { Btn("Edit").IsEnabled=Btn("Delete").IsEnabled=Journal.SelectedItem!=null; }
        void Refresh()
        {
            if (busy || data == null) return;
            bool ok = Start.SelectedDate.HasValue && End.SelectedDate.HasValue && Start.SelectedDate<=End.SelectedDate;
            Txt("Status").Foreground=Paint(ok?"#526F81":"#AC3742");
            if (!ok) {
                Journal.ItemsSource=null; Trial.ItemsSource=null; Btn("Export").IsEnabled=false;
                Txt("Status").Text="Укажите обе даты. Начало периода не может быть позже окончания.";
                Txt("TotalLabel").Text=Txt("Total").Text=Txt("Empty").Text=""; Txt("Count").Text="Проверьте период"; SelectRow(); return;
            }
            from=Start.SelectedDate.Value; to=End.SelectedDate.Value;
            int n;
            if (trial) {
                rows=Ledger.Trial(data,from,to); Trial.ItemsSource=rows; n=rows.Count;
                for(int j=0;j<6;j++)
                    Trial.Columns[j+1].Width=new DataGridLength(rows.Any(r=>r.Values[j]>=1000000m)?161:119);
                var sums=Ledger.Totals(rows);
                Txt("Count").Text="Счетов в ведомости     "+n;
                Txt("TotalLabel").Text="Обороты по дебету и кредиту";
                Txt("Total").Text=Ledger.Money(sums[2])+" ₽  =  "+Ledger.Money(sums[3])+" ₽";
                Txt("Status").Text="Итоговое сальдо    Дт  "+Ledger.Money(sums[4])+" ₽       Кт  "+Ledger.Money(sums[5])+" ₽";
            } else {
                string account=Account.SelectedIndex>0 ? Account.SelectedItem.ToString().Substring(0,2) : null;
                visible=Ledger.Select(data,from,to,account,Query.Text);
                Journal.ItemsSource=visible; n=visible.Count;
                Txt("Count").Text="Проводки     "+n+" из "+data.Count;
                Txt("TotalLabel").Text="Сумма выбранных операций";
                Txt("Total").Text=Ledger.Money(visible.Sum(e=>e.Amount))+" ₽";
                Txt("Status").Text="Двойной щелчок открывает проводку.    Ctrl+N добавляет новую.";
                SelectRow();
            }
            Btn("Export").IsEnabled=n>0;
            Txt("Empty").Text=n>0 ? "" : data.Count==0 ? "Здесь пока нет проводок. Добавьте первую запись в журнале." : "Нет данных за выбранный период. Сбросьте фильтры.";
            Txt("Empty").Visibility=n==0?Visibility.Visible:Visibility.Collapsed;
        }
        public Window Editor(Entry old)
        {
            var w=Load("Edit.xaml");
            w.Owner=View; w.MaxHeight=SystemParameters.WorkArea.Height;
            if(old!=null) w.Title=((TextBlock)w.FindName("EditorTitle")).Text="Изменить проводку";
            var date=(DatePicker)w.FindName("BookDate");
            var doc=(TextBox)w.FindName("Doc"); var memo=(TextBox)w.FindName("Memo");
            var amount=(TextBox)w.FindName("Amount"); var hint=(TextBlock)w.FindName("Hint");
            var d=(ComboBox)w.FindName("Debit"); var c=(ComboBox)w.FindName("Credit");
            var templates=(ComboBox)w.FindName("TemplateBox");
            foreach(var b in new[]{d,c}) {
                b.ItemsSource=Ledger.Accounts.Select(k=>new {Code=k.Key, Name=k.Key+"   "+k.Value}).ToList();
                b.DisplayMemberPath="Name"; b.SelectedValuePath="Code";
            }
            templates.ItemsSource=Ledger.Templates.Select(t=>t[0]).ToArray(); templates.SelectedIndex=0;
            bool changing=false;
            templates.SelectionChanged += (s,e) => {
                if (templates.SelectedIndex<=0) return;
                var t=Ledger.Templates[templates.SelectedIndex]; changing=true;
                d.SelectedValue=t[1]; c.SelectedValue=t[2]; changing=false;
                if(String.IsNullOrWhiteSpace(memo.Text) || Ledger.Templates.Any(p=>p[0]==memo.Text)) memo.Text=t[0];
            };
            d.SelectionChanged += (s,e) => { if(!changing) templates.SelectedIndex=0; };
            c.SelectionChanged += (s,e) => { if(!changing) templates.SelectedIndex=0; };
            date.SelectedDate=old!=null ? old.Date : (demo && data.Count>0 ? data.Max(e=>e.Date) : DateTime.Today);
            if (old!=null) {
                doc.Text=old.Document; memo.Text=old.Memo; amount.Text=Ledger.Money(old.Amount);
                d.SelectedValue=old.Debit; c.SelectedValue=old.Credit;
            }
            ((Button)w.FindName("Save")).Click += (s,e) => {
                try {
                    DateTime parsed;
                    if(!DateTime.TryParse(date.Text,Ledger.Ru,System.Globalization.DateTimeStyles.None,out parsed))
                        throw new ArgumentException("Укажите дату операции.");
                    var item=new Entry { Date=parsed.Date,Document=doc.Text,Memo=memo.Text,Debit=(string)d.SelectedValue,
                        Credit=(string)c.SelectedValue, Amount=Ledger.ParseAmount(amount.Text) };
                    item.Validate();
                    var next=new List<Entry>(data);
                    if(old!=null) next[next.IndexOf(old)]=item; else next.Add(item);
                    if(!Commit(next)) return;
                    w.DialogResult=true;
                    Refresh();
                    if(visible==null || !visible.Contains(item) || !Start.SelectedDate.HasValue || !End.SelectedDate.HasValue || Start.SelectedDate>End.SelectedDate) Reset();
                    Journal.SelectedItem=item; Journal.ScrollIntoView(item);
                    Txt("Status").Text="Проводка "+item.Document+" сохранена. Ведомость учитывает изменения.";
                } catch (ArgumentException ex) { hint.Text=ex.Message; hint.Foreground=Paint("#A52E3E"); }
            };
            return w;
        }
        void Edit(Entry old) { Editor(old).ShowDialog(); }
        void Delete()
        {
            var entry=Journal.SelectedItem as Entry;
            if(entry==null || !Confirm("Удалить проводку "+entry.Document+" на сумму "+entry.Sum+" ₽?")) return;
            var next=new List<Entry>(data); next.Remove(entry);
            if(Commit(next)) { Refresh(); Txt("Status").Text="Проводка удалена."; }
        }
        void Export()
        {
            var dialog=new SaveFileDialog { Filter="Таблица CSV (*.csv)|*.csv", DefaultExt=".csv",
                FileName=(trial?"Ведомость_":"Журнал_")+from.ToString("yyyy-MM-dd")+"_"+to.ToString("yyyy-MM-dd") };
            if(dialog.ShowDialog(View)!=true) return;
            try {
                File.WriteAllText(dialog.FileName,trial?Storage.TrialCsv(rows,from,to):Storage.JournalCsv(visible),new UTF8Encoding(true));
                Txt("Status").Text="Таблица сохранена в "+dialog.FileName;
            } catch(Exception ex) { Error("Ошибка экспорта.\n"+ex.Message); }
        }
    }
}
