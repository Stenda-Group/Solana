-- Solana Cheat: F7, /solana, or F3 then Solana Cheat. The server chooses the menu on every open.
local KEY = "f7"
local menu = nil
local flags = { god = false, never = false, noclip = false }

local function hide()
	menu = nil
	SendNUIMessage({ action = "solana:hide" })
	SetNuiFocus(false, false)
end

local function ask() net.emit("solana:open") end

-- Follow the weapons resource's own F3 list, including an empty list for a restricted player.
local equipment = {}
net.on("weapons:page", function(groups)
	if type(groups) ~= "table" then return end
	local names = {}
	for _, kind in ipairs({ "rifles", "pistols", "melee", "thrown", "tools" }) do
		if type(groups[kind]) ~= "table" then continue end
		for _, name in ipairs(groups[kind]) do
			if type(name) == "string" and #name <= 40 and name:match("^[a-z0-9_%-]+$") then
				table.insert(names, name)
			end
		end
	end
	equipment = names
	if menu and not menu.admin and menu.equipment then
		menu.weapons = names
		SendNUIMessage({ action = "solana:equipment", weapons = names })
	end
end)

net.on("solana:state", function(s)
	if type(s) ~= "table" or type(s.admin) ~= "boolean" then return end
	if s.admin then
		s.flags = flags
	elseif s.equipment then
		s.weapons = equipment
		net.emit("weapons:list")
	end
	if not menu then
		if type(IsNuiReady) == "function" and not IsNuiReady() then return end
		SetNuiFocusKeepInput(false)
		if not SetNuiFocus(true, true) then return end
	end
	local action = if menu then "solana:state" else "solana:show"
	menu = s
	SendNUIMessage({ action = action, state = s })
end)

net.on("solana:said", function(code, extra)
	SendNUIMessage({ action = "solana:said", code = code, extra = extra })
end)

RegisterNUICallback("close", function(_, reply) reply({ ok = true }); hide() end)
RegisterNUICallback("refresh", function(_, reply) reply({ ok = true }); if menu then ask() end end)
RegisterNUICallback("act", function(d, reply)
	if not menu or type(d) ~= "table" or type(d.id) ~= "string" then return reply({ ok = false }) end
	local id, on = d.id, d.on == true
	if not menu.admin then
		-- As in FasterMP chat, execute on the client so the server checks the actual player.
		local a = d.a
		if id == "car" and menu.cars and type(a) == "string" and #a <= 16 and a:match("^%x+$") and not a:match("^0+$") then
			execute("car " .. a)
		elseif id == "weapon" and menu.equipment and type(a) == "string" and table.find(equipment, a) then
			execute("weapon " .. a)
		else
			return reply({ ok = false, why = "refused" })
		end
		return reply({ ok = true, requested = true })
	end
	local ok, why = true, nil
	if id == "heal" then
		ok = health.set(100000)
	elseif id == "revive" then
		health.revive()
	elseif id == "god" then
		flags.god = on
		ped.set({ invincible = on })
	elseif id == "clearwanted" then
		ok = wanted.clear()
	elseif id == "never" then
		flags.never = on
		wanted.set_max(if on then 0 else nil)
		if on then wanted.clear() end
	elseif id == "noclip" then
		flags.noclip = on
		noclip.set(on)
	elseif id == "waypoint" then
		local x, y, z = waypoint()
		if x then teleport.to(x, y, z, true) else ok, why = false, "no_waypoint" end
	elseif id == "repair" then
		ok, why = car.repair()
	elseif id == "flip" then
		ok, why = car.flip()
	elseif id == "ammo" then
		local _, most = ammo.count()
		ok = ammo.fill(most or 9999)
	elseif id == "goto" then
		if type(d.target) == "number" then teleport.player("#" .. d.target) end
	else
		-- The shared world: the server does it, and answers with solana:said.
		net.emit("solana:do", id, d.a, d.b)
		return reply({ ok = true, sent = true })
	end
	reply({ ok = ok ~= false, why = if type(why) == "string" then why else nil })
end)

local function publish()
	if type(ui.page) ~= "function" then return end
	ui.page({ title = "Solana Cheat", rows = { { id = "open", label = "Solana Cheat (F7)" } } })
end
on("resource_started", publish)
on("menu_select", function(id) if id == "open" then ask() end end)
register_command("solana", function() ask() end, { help = "Solana Cheat (F7)" })

local hasKey = type(input.has_key) == "function" and input.has_key(KEY)
on("tick", function()
	if menu then
		if type(IsNuiFocused) == "function" and not IsNuiFocused() then hide() end
		return
	end
	if hasKey and (type(input.overlay_busy) ~= "function" or not input.overlay_busy()) and input.pressed(KEY) then ask() end
end)
