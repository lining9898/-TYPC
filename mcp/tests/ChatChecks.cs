using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using CadDrawingNumber;
using Map=System.Collections.Generic.Dictionary<string,object>;

internal static class ChatChecks
{
    internal static void Run(Action<bool,string> check,string server)
    {
        var json=new JavaScriptSerializer();
        var sent=new List<string>();
        int calls=0;
        string answer="";
        ChatSession New()=>new ChatSession(sent.Add,q=>{calls++;return q.Name;});
        var c=New();
        void Reply(object result){
            var id=((Map)json.DeserializeObject(sent[sent.Count-1]))["id"];
            c.Receive(json.Serialize(new{id,result}));
        }
        void Push(string method,object args)=>c.Receive(json.Serialize(new{method,@params=args}));
        bool Refused(Action action){
            try{action();return false;}catch(InvalidOperationException){return true;}
        }
        void Init(){
            c=New();c.Start();Reply(new{});
            Reply(new{config=new{cli_auth_credentials_store="ephemeral"}});
        }
        c.Start();Reply(new{});
        check(Refused(()=>Reply(new{config=new{cli_auth_credentials_store="file"}})),"no disk login");
        Init();
        var account=new{account=new{type="chatgpt",email="test@example.com"}};
        check(Refused(()=>Reply(account)),"no inherited login");
        Init();Reply(new{account=(object?)null});
        check(c.CanLogin&&!c.Ready,"login required");
        c.Login();
        check(Refused(()=>Reply(new{authUrl="https://chatgpt.com.invalid/"})),"reject unknown login host");
        Init();Reply(new{account=(object?)null});
        c.Login();Reply(new{authUrl="https://auth.openai.com/"});
        Push("account/login/completed",new{success=true});Reply(account);
        Reply(new{data=new[]{new{isDefault=true,model="sample",hidden=false}}});
        check(c.Ready&&!c.Account.Contains("test"),"masked identity");
        c.Output+=text=>answer+=text;
        c.Send("统计","sample",true);
        check(sent[sent.Count-1].Contains("typc_layers")&&sent[sent.Count-1].Contains("isolatedDynamicTools"),"isolated tools");
        var thread=new{id="T",ephemeral=true};
        Reply(new{isolatedDynamicTools=true,thread});Reply(new{turn=new{id="1"}});
        void Tool(string tid,string name,object args)=>c.Receive(json.Serialize(new{id="req",method="item/tool/call",
            @params=new{threadId=tid,turnId="1",tool=name,arguments=args}}));
        Tool("other","typc_layers",new{});Tool("T",McpQuery.Run,new{command="ERASE"});
        check(calls==0,"block other thread and arbitrary commands");
        Tool("T","typc_layers",new{limit=1});
        check(calls==1&&sent[sent.Count-1].Contains("inputText"),"authorized tool result");
        Push("item/agentMessage/delta",new{itemId="a",threadId="T",turnId="1",delta="回答"});
        Push("item/completed",new{threadId="T",turnId="1",item=new{id="a",type="agentMessage",text="回答"}});
        Push("item/completed",new{threadId="T",turnId="1",item=new{id="b",type="agentMessage",text="完成"}});
        Push("turn/completed",new{threadId="T",turn=new{id="1",status="completed"}});
        check(!c.Busy&&answer=="回答\n\n完成","streaming and fallback");
        c.Send("下一条","sample");c.Stop();Reply(new{turn=new{id="2"}});
        check(sent[sent.Count-1].Contains("turn/interrupt"),"stop before reply");
        Reply(new{});Push("turn/completed",new{threadId="T",turn=new{id="2",status="interrupted"}});
        c.Reset();c.Send("新会话","sample");
        check(!sent[sent.Count-1].Contains("typc_layers"),"no drawing tools in free chat");
        check(Refused(()=>Reply(new{thread,isolatedDynamicTools=false})),"require confirmed isolation");
        BuddyChecks.Run(check);
        string file=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".json");
        try{
            check(WorkBuddySetup.Register(file,server),"create WorkBuddy config");
            check(!WorkBuddySetup.Register(file,server),"idempotent");
            File.WriteAllText(file,"{\"mcpServers\":{\"other\":{\"command\":\"原工具\"}}}");
            WorkBuddySetup.Register(file,server);
            var entries=McpTools.Object((Map)json.DeserializeObject(File.ReadAllText(file)),"mcpServers");
            check(McpTools.Text(McpTools.Object(entries,"typc"),"command")==server&&
                McpTools.Text(McpTools.Object(entries,"other"),"command")=="原工具","merge");
            const string conflict="{\"mcpServers\":{\"typc\":{\"command\":\"other\"}}}";
            File.WriteAllText(file,conflict);
            check(Refused(()=>WorkBuddySetup.Register(file,server))&&File.ReadAllText(file)==conflict,"keep conflicting entry");
        }finally{if(File.Exists(file))File.Delete(file);}
    }
}
