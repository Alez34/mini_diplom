using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using MiniDiplom;

class Checks
{
    static int count;
    static void Check(bool value, string name)
    {
        if (!value) throw new Exception("FAIL: "+name);
        Console.WriteLine("PASS  "+name);
        count++;
    }
    static bool Refused(Action f)
    {
        try { f(); return false; } catch(ArgumentException) { return true; }
    }
    static int Main()
    {
        var start = new DateTime(2026,12,1);
        var end = new DateTime(2026,12,31);
        var data = Ledger.Demo();
        foreach(var entry in data) entry.Validate();
        var rows = Ledger.Trial(data,start,end);
        Check(data.Count==6 && rows.Count==7, "six entries, seven accounts");
        Check(Ledger.Totals(rows).SequenceEqual(new decimal[]{0,0,269500,269500,116000,116000}), "month totals");
        Check(rows.Single(r=>r.Code=="60").Closing==-16000, "supplier payable");
        Check(rows.Single(r=>r.Code=="51").Closing==70000, "bank");
        Check(rows.Single(r=>r.Code=="50").Closing==6500, "cash");
        var next=Ledger.Trial(data,start.AddDays(3),end);
        var account=next.Single(r=>r.Code=="60");
        Check(account.Opening==-36000 && account.Dr==20000 && account.Closing==-16000, "opening balance");
        Check(Ledger.Trial(data,end.AddDays(1),end.AddDays(3)).All(r=>r.Dr==0 && r.Cr==0 && r.Opening==r.Closing), "carry forward");
        Check(!Ledger.Trial(data,start.AddMonths(-1),start.AddDays(-1)).Any(), "future transactions excluded");
        Check(Ledger.Select(data,start,end,"60","").Count==2, "filter both sides");
        Check(Ledger.Select(data,start,end,null,"пп-07").Count==1, "document search");
        Check(Ledger.Select(data,start,start,null,"").Count==1, "inclusive range");
        Check(Refused(()=>Ledger.Trial(data,end,start)), "reversed range");
        Check(Ledger.ParseAmount("16 000,50")==16000.50m && Ledger.ParseAmount("0.01")==0.01m,"decimal separators");
        Check(Refused(()=>Ledger.ParseAmount("0")) && Refused(()=>Ledger.ParseAmount("-1")), "non-positive");
        Check(Refused(()=>Ledger.ParseAmount("2,123")), "fractional kopecks");
        Check(Refused(()=>Ledger.ParseAmount("2 5")), "bad thousands");
        var p=new Entry {Date=start.AddDays(6), Memo="Оплата поставщику", Document="ПП-08", Debit="60", Credit="51", Amount=16000m};
        p.Validate(); data.Add(p);
        var result=Ledger.Trial(data,start,end);
        Check(result.Single(r=>r.Code=="60").Closing==0 && result.Single(r=>r.Code=="51").Closing==54000,"settlement");
        Check(Ledger.Totals(result).SequenceEqual(new decimal[]{0,0,285500,285500,100000,100000}),"after settlement totals");
        p.Credit="60"; Check(Refused(p.Validate),"same accounts"); p.Credit="51";
        p.Document=" "; Check(Refused(p.Validate),"missing document"); p.Document="ПП-08";
        p.Memo="=1;\"2\"";
        Check(Storage.JournalCsv(data).Contains("\"'=1;\"\"2\"\"\""), "CSV quoting and formula protection");
        Check(Storage.TrialCsv(rows,start,end).Contains("269500,00;269500,00;116000,00;116000,00"),"CSV totals");
        string path=Path.Combine(Path.GetTempPath(),"provodka-"+Guid.NewGuid().ToString("N")+".xml");
        try {
            Storage.Save(path,data);
            Check(Storage.Read(path,false).Last().Memo==p.Memo,"XML roundtrip");
            data.Remove(p); Storage.Save(path,data);
            Check(Storage.Read(path,false).Count==6 && Storage.Read(path+".bak",false).Count==7,"delete and backup");
            Storage.Save(path,new List<Entry>());
            Check(Storage.Read(path,true).Count==0,"empty journal preserved");
        } finally {
            if(File.Exists(path)) File.Delete(path);
            if(File.Exists(path+".bak")) File.Delete(path+".bak");
        }
        Console.WriteLine(count+" checks passed");
        return 0;
    }
}
