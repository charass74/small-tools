-- ShotTrick 1.2 | single player, Steam 4150720, Windows build 27263398.
-- UE4SS 4.0.0. Only the two player hand additions are eligible.
-- Messages contain a ten-choice card ID, a mode and an expiring session token.
local root = os.getenv("LOCALAPPDATA")
if not root or root == "" then return end
root = root .. "\\ShotTrickEditor\\Deal\\"
local function getrequest()
    local f = io.open(root .. "request.txt", "rb")
    if not f then return nil end
    local s = f:read(128) or ""
    f:close()
    local token, timestamp, mode, id = s:match("^ST12 ([0-9a-f]+) (%d+) (%a+) (%d+)$")
    if not token or #token ~= 32 then return nil end
    local age = os.time() - tonumber(timestamp)
    id = tonumber(id)
    if age < -2 or age > 4 or id < 1 or id > 10 or (mode ~= "once" and mode ~= "each") then return nil end
    return {token=token,mode=mode,id=id}
end

local session, previous, lastTurn, world, busy, inFlight
local hits, lastState, lastWrite = 0, "", 0
local function report(state)
    if not session then return end
    local now = os.time()
    if lastState == state and now == lastWrite then return end
    local f = io.open(root .. "status.txt", "wb")
    if f then
        f:write(string.format("ST12 %s %d %s %d %d",session.token,now,state,hits,session.id))
        f:close()
        lastWrite,lastState = now,state
    end
end
local function valid(object)
    return object ~= nil and (type(object)=="table" or type(object)=="userdata") and object:IsValid()
end
local function first(name)
    local a = FindAllOf(name)
    if a and a[1] and not a[2] and valid(a[1]) then return a[1] end
end
local function key(obj)
    return tostring(obj:GetAddress())
end
local function regular(it)
    if not valid(it) then return false end
    local id = it.SkillItemID
    return type(id) == "number" and id >= 1 and id <= 10 and not it.bAutoRemove
        and not it.bIsSealed and not it.bIsFaceDown
end
local function identity(sub,prog)
    if not valid(sub) or not valid(prog) or not valid(sub.Player) or sub.bIsEventScene then return nil end
    local turn = sub.CurrentTurn
    if type(turn) ~= "number" or turn < 0 then return nil end
    local game = key(prog) .. "/" .. key(sub.Player) .. "/" .. tostring(prog.CurrentRound)
    return game,game .. "/" .. tostring(turn)
end
-- Keep only scalar IDs between game ticks. Unreal object lifetimes are owned by the game.
local function hand(prog)
    local a = prog.CurrentSkillItems
    if not a then return nil end
    local n = a:GetArrayNum()
    if type(n) ~= "number" or n < 0 or n > 64 then return nil end
    local r = {count=n, ids={}, refs={}}
    for i=1,n do
        local obj = a[i]
        if not valid(obj) or type(obj.SkillItemID) ~= "number" then return nil end
        local id = obj.SkillItemID
        r.ids[id] = (r.ids[id] or 0)+1
        r.refs[i] = key(obj) .. ":" .. tostring(id)
    end
    return r
end
local function gained(before,after,id)
    return after and before and after.count > before.count and (after.ids[id] or 0) > (before.ids[id] or 0)
end
local function asset(id)
    local name = string.format("DA_SkillItemV2_%04d",id)
    local path = "/Game/Bacchus/Gameplay/MainGame/SkillItem/" .. name .. "." .. name
    local item = StaticFindObject(path)
    if not valid(item) and type(LoadAsset) == "function" then
        local ok,loaded = pcall(LoadAsset,path:match("^[^.]+"))
        if ok then item=loaded end
        if not valid(item) then item=StaticFindObject(path) end
    end
    if not valid(item) then
        for _,v in ipairs(FindAllOf("BCS_SkillItemDataAsset") or {}) do
            if valid(v) and v.SkillItemID == id and v:GetFullName():sub(-#path) == path then item=v;break end
        end
    end
    if valid(item) and item.SkillItemID == id and item:IsA("/Script/Bacchus.BCS_SkillItemDataAsset") then return item end
end
local function fresh()
    if not session or (session.mode=="once" and hits>0) then return false end
    local r = getrequest()
    return r and r.token==session.token and r.mode==session.mode and r.id==session.id
end
local function complete(turn,after)
    hits=hits+1
    lastTurn,previous,inFlight = turn,after,nil
    report(session.mode=="once" and "done" or "hit")
end
-- Blueprint-driven draws can use the normal grant with a different data asset.
local function beforeAdd(context,param)
    if busy or inFlight or not previous or not fresh() then return end
    local prog = context:get()
    local sub = first("BCS_MainGameSubsystem")
    local g,turn = identity(sub,prog)
    if not g or g~=world or lastTurn==turn then return end
    local old = param:get()
    if not regular(old) or not old:IsA("/Script/Bacchus.BCS_SkillItemDataAsset") then return end
    local before = hand(prog)
    if not before or before.count>previous.count then return end
    if old.SkillItemID~=session.id then
        local pick = asset(session.id)
        if not pick then report("nocard");return end
        param:set(pick)
    end
    inFlight={before=before,turn=turn,owner=key(prog),stamp=os.time()}
end
local function afterAdd(context)
    if not inFlight or busy or not session then return end
    local prog = context:get()
    if not valid(prog) or key(prog)~=inFlight.owner then return end
    local now=hand(prog)
    if gained(inFlight.before,now,session.id) then complete(inFlight.turn,now) end
end
local function register(name)
    local path="/Script/Bacchus.BCS_PlayerProgressSubsystem:"..name
    return pcall(RegisterHook,path,
        function(...) local ok=pcall(beforeAdd,...);if not ok then inFlight=nil end end,
        function(...) local ok=pcall(afterAdd,...);if not ok then inFlight=nil end end)
end
local connected={}
local function connect()
    for _,name in ipairs({"AddCurrentSkillItem","AddCurrentSkillItemAllowOverLimit"}) do
        if not connected[name] then connected[name]=register(name) end
    end
end

-- Some grants happen entirely in native game logic. Use the game's replacement
-- function on a newly gained item only, never a restored, reordered or rerolled hand.
local function firstNew(before,after)
    if after.count<=before.count then return nil end
    local held={}
    for _,v in ipairs(before.refs) do held[v]=(held[v] or 0)+1 end
    local added={}
    for idx,v in ipairs(after.refs) do
        if (held[v] or 0)>0 then held[v]=held[v]-1 else added[#added+1]=idx end
    end
    for _,v in pairs(held) do if v~=0 then return nil end end
    return added[1]
end
local function step()
    local req=getrequest()
    if not req then
        previous,inFlight,world=nil,nil,nil
        return
    end
    if not session or session.token~=req.token then
        session,previous,world,inFlight=req,nil,nil,nil
        lastTurn,hits,lastState=nil,0,""
    end
    if req.id~=session.id or req.mode~=session.mode then return end
    if session.mode=="once" and hits>0 then report("done");return end
    local prog=first("BCS_PlayerProgressSubsystem")
    local sub=first("BCS_MainGameSubsystem")
    local game,turn=identity(sub,prog)
    if not game then previous,inFlight,world=nil,nil,nil;report("wait");return end
    local current=hand(prog)
    if not current then previous,inFlight=nil,nil;report("settle");return end
    if world~=game or not previous then
        world,previous,inFlight=game,current,nil
        connect()
        report("ready")
        return
    end
    if inFlight then
        if gained(inFlight.before,current,session.id) then complete(inFlight.turn,current);return end
        if current.count<=inFlight.before.count and os.time()<=inFlight.stamp then return end
        inFlight=nil
    end
    local oldHand=previous
    previous=current
    if lastTurn==turn then report("hit");return end
    local i=firstNew(oldHand,current)
    if not i then report("ready");return end
    local old=prog.CurrentSkillItems[i]
    if not regular(old) then report("declined");return end
    if old.SkillItemID==session.id and gained(oldHand,current,session.id) then complete(turn,current);return end
    local pick=asset(session.id)
    if not pick then report("nocard");return end
    if not fresh() then return end
    busy=true
    local ok=pcall(function() prog:ReplaceCurrentSkillItem(old,pick) end)
    busy=false
    local after=hand(prog)
    previous=after
    if ok and after and after.count==current.count and (after.ids[session.id] or 0)==(current.ids[session.id] or 0)+1 then
        complete(turn,after)
    else
        report(ok and "declined" or "missing")
    end
end
local queued=false
LoopAsync(135,function()
    if queued then return false end
    queued=true
    local ok=pcall(ExecuteInGameThread,function()
        local good=pcall(step)
        if not good then busy=false;previous=nil;inFlight=nil;pcall(report,"error") end
        queued=false
    end)
    if not ok then queued=false end
    return false
end)

