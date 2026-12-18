-- Solana Cheat. Guests use the server's regular chat commands as themselves.
-- Only admins get the world state and can request actions through solana:do.

-- The weapons the weapons resource gives (its weapons.txt): the only ones FasterMP has checked.
local ORDER = { "pistol", "rifle", "bat", "golf-club", "sledgehammer", "machete", "hunting-knife", "crowbar",
	"molotov", "sticky-bomb", "frag-grenade", "flash-grenade", "flashlight", "binoculars", "fishing-rod" }
local WEAPONS = {}
for _, name in ipairs(ORDER) do WEAPONS[name] = true end
local WEATHER = { sunny = true, clear = true, clouds = true, overcast = true, fog = true, drizzle = true, rain = true,
	thunder = true, hurricane = true, cycle = true }
local MAX_MONEY = 10000000

net.limit("solana:open", 5, 1000)
net.limit("solana:do", 10, 1000)

local function say(id, code, extra) net.emit(id, "solana:said", code, extra) end
local function whole(n) return type(n) == "number" and n == math.floor(n) end

local function state(src)
	if not is_admin(src) then
		local guest = { admin = false, cars = false, equipment = false }
		for _, c in ipairs(commands()) do
			if not c.restricted then
				if c.name == "car" then guest.cars = true end
				if c.name == "weapon" then guest.equipment = true end
			end
		end
		return guest
	end
	local list = {}
	for _, p in ipairs(players()) do table.insert(list, { id = p.id, name = p.name }) end
	local w = world.get()
	-- The money is FasterMP Online's wallet: nothing when that mode does not run here.
	local cash, why = call("online", "balance", src)
	return { admin = true, me = src, players = list, weapons = ORDER, online = why == nil, wallet = cash,
		time = string.format("%02d:%02d", w.hour or 12, w.minute or 0), weather = w.weather }
end

net.on("solana:open", function(src) net.emit(src, "solana:state", state(src)) end)

-- The weapons resource gives one weapon every three seconds to a player: the rest waits here.
local waiting = {}
on("player_left", function(p) waiting[p.id] = nil end)
local function give(id, name)
	waiting[id] = waiting[id] or {}
	table.insert(waiting[id], name)
end
set_interval(3200, function()
	for id, list in pairs(waiting) do
		if not player(id) or not is_admin(id) then
			waiting[id] = nil
			continue
		end
		local name = table.remove(list, 1)
		if name then
			give_weapon(id, name)
			say(id, "weapon", name)
		end
		if #list == 0 then waiting[id] = nil end
	end
end)

net.on("solana:do", function(src, what, a, b)
	if not is_admin(src) then return say(src, "refused") end
	if what == "car" then
		if type(a) ~= "string" or #a > 16 or not a:match("^%x+$") then return end
		say(src, if spawn_car(src, a) then "car" else "car_failed")
	elseif what == "delcar" then
		local p = player(src)
		local obj = p and p.car and p.car.object
		say(src, if obj and remove_object(obj) then "delcar" else "no_car")
	elseif what == "weapon" then
		if a == "all" then
			for _, name in ipairs(ORDER) do give(src, name) end
			say(src, "weapons_queued", #ORDER)
		elseif WEAPONS[a] then
			give(src, a)
		end
	elseif what == "money" then
		local to = if whole(b) and player(b) then b else src
		if not whole(a) or a < 1 or a > MAX_MONEY then return end
		local paid, why = call("online", "pay", to, a, "Solana")
		if paid then say(src, "money", a) else say(src, if why then "no_online" else "money_failed") end
		if paid and to ~= src then say(to, "money_in", a) end
	elseif what == "time" then
		if type(a) == "string" and a:match("^%d%d:%d%d$") and world.set_time(a) then say(src, "done") end
	elseif what == "weather" then
		if WEATHER[a] and world.set_weather(a, true) then say(src, "done") end
	elseif what == "cops" then
		world.set_cops(a == true)
		say(src, "done")
	elseif what == "traffic" then
		if type(a) == "number" and a >= 0 and a <= 1 and world.set_traffic(a) then say(src, "done") end
	end
end)
