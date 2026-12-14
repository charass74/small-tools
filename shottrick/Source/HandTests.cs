using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ShotTrick {
 // All tests operate on in-memory copies. No game hooks or save writes.
 internal static class HandTests {
  static void Check(bool condition,string label){
   if(!condition)throw new Exception("Hand test failed: "+label);
  }
  static void RequireReadOnly(SaveData save,string slot,int id){
   try{save.Apply(new Dictionary<string,int>{{slot,id}});}
   catch(InvalidDataException){return;}
   throw new Exception("Unprotected hand slot: "+slot+" = "+id);
  }
  static void TestAppends(byte[] source,int start,int originalSize){
   // Construct shorter and longer fixtures from this exact V19 container.
   // The original file is never opened by this test.
   int countField=start-4, sizeField=start-9, suffix=start+originalSize*4;
   Check(BitConverter.ToInt32(source,countField)==originalSize&&BitConverter.ToInt32(source,sizeField)==4+originalSize*4,"layout");
   for(int size=0;size<=9;size++){
    var sample=new byte[source.Length+(size-originalSize)*4];
    Buffer.BlockCopy(source,0,sample,0,start);
    Buffer.BlockCopy(BitConverter.GetBytes(4+size*4),0,sample,sizeField,4);
    Buffer.BlockCopy(BitConverter.GetBytes(size),0,sample,countField,4);
    for(int j=0;j<size;j++)sample[start+j*4]=(byte)(j%3+1);
    Buffer.BlockCopy(source,suffix,sample,start+size*4,source.Length-suffix);
    var original=SaveData.Parse(sample);
    var draft=new Draft(original);draft.FillToEight(6);
    bool fillable=size>=1&&size<=7;
    Check(original.CanFillHand==fillable,"size policy");
    RequireReadOnly(original,SaveData.HandLength,8);
    if(!fillable){
     Check(draft.Count==0&&original.Apply(draft.Changes()).SequenceEqual(sample),"no extension outside policy");
     continue;
    }
    var grown=original.Apply(draft.Changes());
    Check(grown.Length==sample.Length+(8-size)*4,"extension bytes");
    Check(grown.Skip(start+32).SequenceEqual(source.Skip(suffix)),"exact trailing data");
    Check(grown.Take(sizeField).SequenceEqual(sample.Take(sizeField)),"exact header");
    var parsed=SaveData.Parse(grown);
    Check(parsed.HandCount==8&&draft.HandCount==8,"extension reparse");
    for(int i=0;i<8;i++)Check(parsed.Values[SaveData.HandKey(i)]==(i<size?i%3+1:6),"existing and appended cards");
    draft.Set(SaveData.HandKey(7),9);
    draft.Set(Draft.Money,draft.Read(Draft.Money)==999?850:999);
    draft.Set(Draft.Xp,draft.Read(Draft.Xp)==2000?1999:2000);
    var mixed=draft.Changes();var both=SaveData.Parse(original.Apply(mixed));
    Check(mixed.All(kv=>both.Values[kv.Key]==kv.Value),"appending with edits before and after array");
    draft.ResetHand();Check(draft.HandCount==size&&draft.Changed(Draft.Money)&&!draft.Has(SaveData.HandKey(7)),"undo extension only");
    sample[start]=101;
    var guarded=new Draft(SaveData.Parse(sample));guarded.FillToEight(5);
    Check(guarded.Count==0&&!guarded.Original.CanFillHand,"do not extend special hands");
   }
  }
  internal static void Run(byte[] bytes){
   byte[] pristine=(byte[])bytes.Clone();
   var original=SaveData.Parse(bytes);
   var draft=new Draft(original);
   int count=original.HandCount;
   var slots=Enumerable.Range(0,count).Select(SaveData.HandKey).ToArray();
   var known=slots.Where(draft.Has).ToArray();
   Check(draft.Count==0,"no pending edits");
   RequireReadOnly(original,SaveData.HandField,2);
   RequireReadOnly(original,SaveData.HandKey(count),1);
   RequireReadOnly(original,SaveData.HandKey(-1),1);
   Check(known.Length==slots.Count(k=>CardCatalog.Valid(original.Values[k])),"only normal cards editable");
   if(known.Length==0){
    draft.FillHand(1);
    Check(draft.Count==0,"empty or protected hand");
    Console.WriteLine("PASS empty or fully protected hand");
    return;
   }
   var first=known[0];
   int replacement=draft.Read(first)==1?2:1;
   foreach(int id in new[]{-1,0,11,101,201,Int32.MaxValue}){
    RequireReadOnly(original,first,id);
    draft.Set(first,id);Check(draft.Error!="","reject ID "+id);
   }
   draft.Set(first,replacement);
   Check(draft.Error==""&&draft.Count==1,"single card draft");
   byte[] single=original.Apply(draft.Changes());
   int at=-1;
   for(int p=0;p<single.Length;p++){
    if(single[p]==pristine[p])continue;
    Check(at==-1,"single card changed only the low byte");
    at=p;
   }
   Check(at>=0,"replacement took effect");
   TestAppends(pristine,at-4*Array.IndexOf(slots,first),count);
   var one=SaveData.Parse(single);
   Check(one.HandCount==count&&one.Values[first]==replacement,"slot reparsed");
   Check(slots.Where(k=>k!=first).All(k=>one.Values[k]==original.Values[k]),"other slots held");
   for(int id=1;id<=10;id++){
    draft.FillHand(id);
    var changes=draft.Changes();
    Check(changes.Keys.All(SaveData.IsHandKey),"bulk fill isolated");
    var bulk=original.Apply(changes);var applied=SaveData.Parse(bulk);
    Check(applied.HandCount==count&&bulk.Length==pristine.Length,"hand length preserved");
    for(int i=0;i<count;i++){
     int want=draft.Has(slots[i])?id:draft.Read(slots[i]);
     Check(applied.Values[slots[i]]==want&&applied.Lists[SaveData.HandField][i]==want.ToString(),"bulk slot "+i);
    }
    Check(applied.Apply(changes.ToDictionary(c=>c.Key,c=>draft.Read(c.Key))).SequenceEqual(pristine),"byte-exact undo");
   }
   draft.Set(Draft.Money,draft.Read(Draft.Money)==999?123:999);
   draft.ResetHand();
   Check(draft.Count==1&&draft.Changed(Draft.Money),"reset preserves other drafts");
   foreach(int guard in new[]{0,101,204,-1}){
    byte[] mock=(byte[])pristine.Clone();
    Buffer.BlockCopy(BitConverter.GetBytes(guard),0,mock,at,4);
    var data=SaveData.Parse(mock);
    var mixed=new Draft(data);mixed.FillHand(3);
    Check(!mixed.Has(first),"locked slot");
    RequireReadOnly(data,first,2);
    var after=SaveData.Parse(data.Apply(mixed.Changes()));
    Check(after.Values[first]==guard&&after.HandCount==count,"protected card retained");
   }
   Check(pristine.SequenceEqual(bytes),"input untouched");
   Console.WriteLine("PASS hand: "+count+" slots, all 10 choices, ordinary/special guards, reset, byte-exact undo");
  }
 }
}
