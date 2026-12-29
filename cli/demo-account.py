#!/usr/bin/env python3
"""Writes a made-up account into a data folder with a catalog, for pictures. demo-account.py <data folder>"""
import json, random, sys, datetime
folder = sys.argv[1]
c = json.load(open(folder + "/catalog.json"))
r = random.Random(7)
steps = [20, 40, 50, 60, 70, 80]
builds = {b["CharacterId"]: b for b in c["GameBuilds"]}
subs = {"CritBase": .02, "CritDamageBase": .04, "AtkUp": .0125, "AtkAdd": 8, "HPMaxAdd": 100, "HPMaxUp": .0125, "DamageUpGeneralBase": .01, "DefUp": .0125}
subs = {k: v for k, v in subs.items() if k in c["Stats"]}
people, arcs, gear = [], [], []
some = sorted(x for x in c["Characters"] if x in builds)
for n, id in enumerate(r.sample(some, min(18, len(some)))):
    who, build = c["Characters"][id], builds[id]
    level = r.choice([40, 60, 70, 80, 80])
    people.append(dict(Id=id, Level=level, Ascension=steps.index(level), Awakening=r.choice([0, 0, 0, 1, 2, 6]), Bond=r.randint(3, 10),
        Skills={s["Id"]: r.randint(max(1, level // 10 - 2), min(10, level // 8)) if s["Kind"] == "Active" else 1 for s in who["Skills"]}, Stats={"HPMaxAdd": level * 240 + r.randint(0, 900)}))
    arcs.append(dict(InstanceId=f"arc{n}", Id=r.choice(build["Arcs"])["Id"], Level=r.choice([60, 70, 80]), Ascension=5, Refinement=r.choice([1, 1, 2, 5]), CharacterId=id))
    def piece(gid, main, cells):
        level = r.choice([12, 16, 20, 20])
        gear.append(dict(InstanceId=f"gear{len(gear)}", Id=gid, Level=level, MainStats=main, CharacterId=id, Cells=cells,
            SubStats=[dict(StatId=s, Value=round(subs[s] * r.randint(1, 4), 4)) for s in r.sample(sorted(subs), 4)]))
    disc = [g for g in c["Gear"].values() if g["Kind"] == "Cartridge" and g["Rarity"] == "Orange" and g.get("SetId") == build["Sets"][0]["Id"]]
    if disc: piece(disc[0]["Id"], [next((m for m in build["MainStats"] if m in disc[0]["MainStats"]), next(iter(disc[0]["MainStats"])))], [])
    for m in build["Layout"]: piece(m["GearId"], [s for s in ("AtkAdd", "HPMaxAdd") if s in c["Gear"][m["GearId"]]["MainStats"]], m["Cells"])
ids = [p["Id"] for p in people]
json.dump(dict(ScannedAt=datetime.datetime.now(datetime.timezone.utc).isoformat().replace("+00:00", "Z"), Characters=people, Arcs=arcs, Gear=gear,
    Items={i: r.randint(1, 60) for i in r.sample(sorted(c["Items"]), 200)}, Teams=[dict(Name="Team 1", CharacterIds=ids[:4], FromGame=True)], ActiveTeam=ids[:4]), open(folder + "/account.json", "w"))
print(ids)
