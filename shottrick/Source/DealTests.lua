-- Run with Lua 5.4 from Source: lua DealTests.lua
-- Only the module under test is read from disk. All game calls, files and time
-- visible to the module are simulated. No UE4SS or running game is needed.
local function scenario()
    local t = {now = 1797130000, clock = 0, files = {}, timers = {}, hooks = {}, writes = 0}
    local nextAddress = 10000
    local function object(class, path)
        nextAddress = nextAddress + 16
        local id = nextAddress
        local o = {}
        function o:IsValid() return true end
        function o:GetAddress() return id end
        function o:GetFullName() return class .. " " .. (path or ("Transient." .. class .. "_" .. id)) end
        function o:GetFName()
            return {ToString = function() return self:GetFullName():match("([^%.]+)$") end}
        end
        function o:IsA(cls)
            if type(cls) == "table" then cls = cls:GetFullName() end
            return cls:match("([^%.]+)$") == class
        end
        function o:GetClass() return object("Class", "/Script/Bacchus." .. class) end
        return o
    end
    local function card(n, asTemplate)
        local base = string.format("DA_SkillItemV2_%04d", n)
        local asset = "/Game/Bacchus/Gameplay/MainGame/SkillItem/" .. base .. "." .. base
        local c = object("BCS_SkillItemDataAsset", asTemplate and asset or nil)
        c.SkillItemID, c.bIsSpecial = n, n > 10
        c.bIsSealed, c.bIsFaceDown, c.bAutoRemove = false, false, false
        c.bCanSelect = true
        return c
    end
    local models, paths = {}, {}
    for i=1,10 do
        models[i] = card(i, true)
        paths[models[i]:GetFullName():match(" (/Game/.*)$")] = models[i]
    end
    local subsys = object("BCS_MainGameSubsystem")
    subsys.CurrentTurn, subsys.bIsEventScene, subsys.Player = 3, false, object("BP_Drinker_Player_C")
    subsys.CurrentPhase = "Bacchus.MainGame.State.DrawCard"
    local prog = object("BCS_PlayerProgressSubsystem")
    local hand = {card(1), card(2)}
    function hand:GetArrayNum() return #self end
    prog.CurrentRound, prog.CurrentGameLevel, prog.CurrentSkillItems = 1, 2, hand
    function prog:GetCurrentSkillItems() return self.CurrentSkillItems end
    function prog:GetHandLimit() return 8 end
    function prog:MakeSkillItemInstance(template) return card(template.SkillItemID) end
    function prog:ReplaceCurrentSkillItem(old, new)
        assert(new:IsA("BCS_SkillItemDataAsset"))
        for i,v in ipairs(hand) do
            if v == old then
                t.writes = t.writes + 1
                hand[i] = card(new.SkillItemID)
                return
            end
        end
        error("Attempted replacement of an absent card")
    end
    t.main, t.prog, t.hand = subsys, prog, hand
    local defs = {BCS_PlayerProgressSubsystem = {prog}, BCS_MainGameSubsystem = {subsys},
                  BCS_SkillItemDataAsset = models}
    local function static(path)
        path = path:gsub("^%S+ ", "")
        if path:match("^/Script/Bacchus%.") then
            return object(path:find(":", 1, true) and "Function" or "Class", path)
        end
        return paths[path]
    end
    local function basename(path) return path:match("([^/\\]+)$") end
    local function open(path, mode)
        local key = basename(path)
        if (mode or "r"):sub(1,1) == "r" then
            if not t.files[key] then return nil, "absent" end
            local stream = t.files[key]
            return {
                read = function(_, fmt)
                    if #stream == 0 then return nil end
                    local n = type(fmt) == "number" and fmt or #stream
                    local result = stream:sub(1,n)
                    stream = stream:sub(n+1)
                    return result
                end,
                close = function() return true end
            }
        end
        local content = ""
        return {
            write = function(self,...)
                for i=1,select("#", ...) do content = content .. tostring(select(i,...)) end
                return self
            end,
            flush = function() return true end,
            close = function() t.files[key] = content; return true end
        }
    end
    local env = {
        os = {
            time = function() return t.now end,
            clock = function() return t.clock end,
            getenv = function(k) if k == "LOCALAPPDATA" then return "X:\\Virtual" end end,
            remove = function(path) t.files[basename(path)] = nil; return true end,
            rename = function(a,b)
                t.files[basename(b)],t.files[basename(a)] = t.files[basename(a)],nil
                return true
            end
        },
        io = {open = open},
        FindAllOf = function(class) return defs[class] end,
        FindFirstOf = function(class) return (defs[class] or {})[1] end,
        StaticFindObject = static, LoadAsset = static,
        LoopAsync = function(ms, cb) table.insert(t.timers, {ms=ms, cb=cb}) end,
        ExecuteInGameThread = function(cb) cb() end,
        RegisterHook = function(path, pre, post)
            t.hooks[path] = {pre=pre, post=post}
            return 1,2
        end
    }
    for _,name in ipairs({"_VERSION","math","string","table","utf8","assert","error","ipairs","pairs",
                          "next","pcall","xpcall","select","tostring","tonumber","type","print","rawget",
                          "rawset","getmetatable","setmetatable","rawequal","unpack"}) do env[name] = _G[name] end
    env._G = env
    assert(loadfile("ShotTrickDeal.lua", "t", env))()
    function t:tick(n)
        assert(#self.timers > 0, "module did not start its polling loop")
        for _=1,n or 1 do
            for _,timer in ipairs(self.timers) do
                self.clock = self.clock + timer.ms/1000
                if not timer.stop then timer.stop = timer.cb() == true end
            end
        end
    end
    function t:request(mode, target, age)
        self.seq = (self.seq or 0) + 1
        self.token = string.format("%032x", self.seq)
        self.target = target
        self.files["request.txt"] = table.concat({"ST12",self.token,self.now-(age or 0),mode,target}," ")
        self:tick(4)
    end
    function t:ack(hits, expected)
        local line = self.files["status.txt"] or ""
        local token, stamp, state, count, target = line:match("^ST12 (%x+) (%d+) (%a+) (%d+) (%d+)%s*$")
        assert(token==self.token and math.abs(tonumber(stamp)-self.now) <= 4 and tonumber(count)==hits
               and tonumber(target)==self.target and expected[state], "Unexpected status: " .. line)
    end
    function t:advance()
        self.main.CurrentTurn = self.main.CurrentTurn + 1
        self.now = self.now + 1
        self:tick(3)
    end
    local function param(v)
        return {get = function() return v end, set = function(_,x) v = x end}
    end
    function t:draw(id, hook, expectedAtDeal)
        local before = {}
        for i,o in ipairs(hand) do before[i] = o.SkillItemID end
        local own, input = param(prog), param(models[id] or card(id))
        local h
        if hook then
            h = assert(self.hooks["/Script/Bacchus.BCS_PlayerProgressSubsystem:" .. hook], "missing " .. hook)
            if h.pre then h.pre(own, input) end
        end
        if expectedAtDeal then
            assert(input:get().SkillItemID == expectedAtDeal, "pre-deal choice failed: " .. input:get().SkillItemID)
        end
        table.insert(hand, card(input:get().SkillItemID))
        if h and h.post then h.post(own, input) end
        self.now = self.now + 1
        self:tick(5)
        assert(#hand == #before + 1)
        for i,v in ipairs(before) do assert(hand[i].SkillItemID == v, "existing hand changed") end
        return hand[#hand].SkillItemID
    end
    return t
end

local add = "AddCurrentSkillItem"
local once, each = {done=true}, {hit=true, ready=true}
local a = scenario()
a:request("once", 6)
assert(a:draw(1, add, 6) == 6)
a:ack(1, once)
assert(a:draw(2, add, 2) == 2)
print("PASS one-shot replacement, unchanged earlier slots and no duplicate")
local b = scenario()
b:request("each", 9)
assert(b:draw(2, add, 9) == 9)
b:ack(1, each)
assert(b:draw(1, add, 1) == 1)
b:advance()
assert(b:draw(3, add, 9) == 9)
b:ack(2, each)
print("PASS repeat across turns, second card in same turn untouched")
local c = scenario()
c:request("each", 7)
c:request("off", 7)
assert(c:draw(2, add, 2) == 2 and c.writes == 0)
c:request("once", 7, 120)
assert(c:draw(1, add, 1) == 1 and c.writes == 0)
print("PASS disabled and expired commands")
local d = scenario()
d:request("once", 10)
assert(d:draw(2) == 10 and d.writes == 1)
d:ack(1, once)
assert(d:draw(3) == 3 and d.writes == 1)
print("PASS new-card fallback without callback")
local e = scenario()
e:request("once", 8)
assert(e:draw(3, "AddCurrentSkillItemAllowOverLimit", 8) == 8)
e:ack(1, once)
print("PASS alternate deal path")
local f = scenario()
f:request("each", 4)
f.now = f.now + 10
assert(f:draw(2, add, 2) == 2 and f.writes == 0)
print("PASS editor heartbeat expired between timer and draw")
local g = scenario()
g:request("once", 4)
g.hand[1],g.hand[2] = g.hand[2],g.hand[1]
g:tick(3)
assert(g.hand[1].SkillItemID == 2 and g.hand[2].SkillItemID == 1 and g.writes == 0)
assert(g:draw(101, add, 101) == 101 and g.writes == 0)
assert(g:draw(1, add, 4) == 4)
g:ack(1, once)
print("PASS reordered hand and special item skipped")
local h = scenario()
h:request("once", 5)
h.main.bIsEventScene = true
assert(h:draw(1, add, 1) == 1 and h.writes == 0)
h.main.bIsEventScene = false
h:tick(3)
assert(h:draw(2, add, 5) == 5)
h:ack(1, once)
print("PASS event hand preserved and normal draw resumed")
