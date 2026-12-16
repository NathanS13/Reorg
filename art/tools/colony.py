from lib import *

R.seed(33)
s = []
s.append('<svg width="1280" height="800" viewBox="0 0 1280 800" role="img" aria-label="RimWorld-style top-down view of a safehouse with a lab, bunks and packing room, a grow plot outside, and a rival gang approaching">')
s.append(DEFS)
# ground
s.append(grass(0, 0, 1280, 800, base='#66803f'))
s.append('<g filter="url(#rough)">' + '<rect x="70" y="60" width="860" height="520" fill="#8f7048"/>' + '</g>')
s.append(dirt(90, 80, 820, 480, '#8d6f48'))
# road bottom
s.append('<rect x="0" y="656" width="1280" height="144" fill="#a9aaa5"/><rect x="0" y="672" width="1280" height="112" fill="url(#asph)"/><path d="M0 728H1280" stroke="#e8c13a" stroke-width="3" stroke-dasharray="28 20"/>')
s.append('<g filter="url(#rough)" opacity=".5"><ellipse cx="300" cy="700" rx="90" ry="12" fill="#222"/></g>')
# floors
s.append('<rect x="128" y="96" width="288" height="224" fill="url(#steel)"/>')
s.append('<rect x="416" y="96" width="320" height="224" fill="url(#wood)"/>')
s.append('<rect x="128" y="320" width="400" height="160" fill="url(#conc)"/>')
s.append('<rect x="528" y="320" width="208" height="160" fill="url(#wood)"/>')
# floor shading
s.append('<rect x="128" y="96" width="608" height="384" fill="#000" opacity=".06"/>')
s.append('<g filter="url(#blur8)" opacity=".35"><ellipse cx="270" cy="200" rx="90" ry="70" fill="#ffd9a0"/><ellipse cx="580" cy="200" rx="100" ry="70" fill="#ffd9a0"/></g>')
# rugs
s.append('<rect x="460" y="190" width="120" height="70" fill="#7a2f2f" stroke="#4a1a1a" stroke-width="2"/><rect x="468" y="198" width="104" height="54" fill="none" stroke="#d8c08a" stroke-width="1.5" stroke-dasharray="6 3"/>')
# lab benches
def bench(x, y, w=96, h=36):
    o = f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="2" fill="#1c1e20" filter="url(#sh2)"/><rect x="{x+2}" y="{y+2}" width="{w-4}" height="{h-4}" fill="url(#gmd)"/><path d="M{x+3} {y+3}H{x+w-3}" stroke="#fff" stroke-opacity=".35"/>'
    return o
o = ''
o += bench(144, 112, 128, 36)
o += '<circle cx="170" cy="130" r="9" fill="#2a2d31"/><circle cx="170" cy="130" r="6" fill="#ff8a1f"/><circle cx="170" cy="130" r="16" fill="url(#glowO)"/>'
o += '<circle cx="204" cy="130" r="9" fill="#2a2d31"/><circle cx="204" cy="130" r="6" fill="#ff8a1f"/><circle cx="204" cy="130" r="16" fill="url(#glowO)"/>'
o += '<circle cx="246" cy="130" r="7" fill="#cfeaf2" stroke="#3b6b80" stroke-width="1.5" opacity=".9"/><circle cx="246" cy="130" r="3" fill="#6fd0a0"/>'
o += bench(300, 112, 96, 36)
o += '<rect x="308" y="120" width="24" height="20" fill="#e9e5d6" stroke="#333"/><rect x="340" y="120" width="14" height="20" fill="#2b3a2f"/><text x="347" y="134" font-family="monospace" font-size="7" text-anchor="middle" fill="#7dff9b">12.4</text><circle cx="372" cy="130" r="8" fill="#6aa63a" stroke="#244018"/><circle cx="372" cy="130" r="4" fill="#8fd05a"/>'
o += bench(144, 232, 96, 36)
o += '<rect x="152" y="240" width="20" height="20" rx="1" fill="#b78a56" stroke="#5a3f21"/><rect x="178" y="240" width="20" height="20" rx="1" fill="#b78a56" stroke="#5a3f21"/><rect x="204" y="242" width="24" height="16" fill="#e8e6e0" stroke="#555"/>'
s.append(o)
# mini machine in lab
s.append(cooker(300, 200))
s.append(pipe([(396, 248), (396, 210), (404, 210)], 6))
# shelves lab right wall (against x=410)
for i in range(4):
    s.append(f'<rect x="384" y="{240+i*18}" width="22" height="14" fill="#2a2d31"/><rect x="386" y="{242+i*18}" width="8" height="10" fill="{["#b8302c","#3f86b8","#e5a823","#6aa63a"][i]}"/><rect x="396" y="{242+i*18}" width="8" height="10" fill="{["#e0e0e0","#b78a56","#8a949c","#b8302c"][i]}"/>')
# beds
def bed(x, y, col, pillow='#f0eee6'):
    return (f'<rect x="{x}" y="{y}" width="40" height="72" rx="3" fill="#1e1710" filter="url(#sh2)"/><rect x="{x+2}" y="{y+2}" width="36" height="68" rx="2" fill="#6b4a2a"/>'
            f'<rect x="{x+4}" y="{y+4}" width="32" height="62" rx="3" fill="{col}" stroke="#222" stroke-width="1"/><rect x="{x+7}" y="{y+7}" width="26" height="14" rx="5" fill="{pillow}" stroke="#555" stroke-width=".8"/><path d="M{x+6} {y+32}H{x+34}" stroke="#000" stroke-opacity=".2"/><path d="M{x+6} {y+44}H{x+34}" stroke="#fff" stroke-opacity=".15"/>')
s.append(bed(432, 110, '#4a7aa8')); s.append(bed(482, 110, '#a8584a'))
s.append(bed(640, 110, '#5a8a5a')); s.append(bed(690, 110, '#8a7a4a'))
# dresser
s.append('<rect x="560" y="106" width="56" height="30" rx="2" fill="#1e1710" filter="url(#sh2)"/><rect x="562" y="108" width="52" height="26" fill="url(#gwood)"/><path d="M562 121H614M588 108V134" stroke="#4a3220"/><circle cx="575" cy="114" r="1.6" fill="#e5c84a"/><circle cx="601" cy="114" r="1.6" fill="#e5c84a"/>')
# kitchen/dining
s.append('<rect x="572" y="344" width="64" height="40" rx="3" fill="#1e1710" filter="url(#sh)"/><rect x="574" y="346" width="60" height="36" rx="2" fill="url(#gwood)"/><circle cx="590" cy="364" r="7" fill="#e8e6e0" stroke="#666"/><circle cx="618" cy="360" r="6" fill="#e8e6e0" stroke="#666"/><rect x="600" y="372" width="12" height="7" fill="#c0392b"/>')
for (cx, cy) in [(582, 336), (626, 336), (582, 394), (626, 394)]:
    s.append(f'<rect x="{cx-9}" y="{cy-9}" width="18" height="18" rx="3" fill="#6a4a2b" stroke="#2b1c0c" filter="url(#sh2)"/><rect x="{cx-6}" y="{cy-6}" width="12" height="12" rx="2" fill="#8d6538"/>')
s.append('<rect x="684" y="336" width="40" height="52" rx="2" fill="#2a2d31" filter="url(#sh2)"/><circle cx="696" cy="350" r="7" fill="#1a1a1a" stroke="#555"/><circle cx="712" cy="350" r="7" fill="#1a1a1a" stroke="#555"/><circle cx="696" cy="372" r="7" fill="#1a1a1a" stroke="#555"/><circle cx="712" cy="372" r="7" fill="#1a1a1a" stroke="#555"/><circle cx="696" cy="350" r="3" fill="#ff5a3a"/>')
# packing room
for (cx, cy, r) in [(152, 352, 3), (182, 350, -5), (166, 382, 6), (206, 376, 0), (152, 414, -4), (188, 420, 5), (222, 410, -7)]:
    s.append(crate(cx, cy, 28, r))
s.append('<rect x="256" y="344" width="112" height="44" rx="3" fill="#1c1e20" filter="url(#sh2)"/><rect x="258" y="346" width="108" height="40" fill="url(#gmd)"/>')
for i, bx in enumerate((266, 292, 318, 344)):
    s.append(f'<rect x="{bx}" y="352" width="20" height="28" rx="1.5" fill="#d9d3c3" stroke="#7a735f"/><path d="M{bx+4} 358H{bx+16}M{bx+4} 364H{bx+16}" stroke="#9a937f"/><rect x="{bx+4}" y="370" width="12" height="6" fill="#6aa63a"/>')
s.append('<rect x="392" y="344" width="108" height="44" rx="3" fill="#1c1e20" filter="url(#sh2)"/><rect x="394" y="346" width="104" height="40" fill="url(#gmd)"/>')
for i in range(6):
    s.append(f'<rect x="{400+i*16}" y="354" width="12" height="12" fill="{["#6aa63a","#6aa63a","#e9f28c","#6aa63a","#e9f28c","#6aa63a"][i]}" rx="2" stroke="#244018"/>')
s.append('<rect x="404" y="428" width="96" height="40" rx="3" fill="#1c1e20" filter="url(#sh2)"/><rect x="406" y="430" width="92" height="36" fill="#2b3a2f"/><text x="452" y="454" font-family="monospace" font-size="14" text-anchor="middle" fill="#7dff9b">STOCK 312</text>')
# walls
s.append(wall_h(122, 742, 96, gaps=[(200, 232), (500, 532)]))
s.append(wall_h(122, 742, 480, gaps=[(300, 364)]))
s.append(wall_v(122, 96, 480)); s.append(wall_v(742, 96, 480, gaps=[(130, 160), (400, 430)]))
s.append(wall_v(416, 96, 320, gaps=[(224, 256)]))
s.append(wall_h(122, 742, 320, gaps=[(288, 320), (576, 608)]))
s.append(wall_v(528, 320, 480, gaps=[(430, 462)]))
s.append(window_h(200, 232, 96)); s.append(window_h(500, 532, 96)); s.append(window_v(742, 130, 160)); s.append(window_v(742, 400, 430))
s.append(door_h(288, 320, 320)); s.append(door_h(576, 608, 320)); s.append(door_v(416, 224, 256)); s.append(door_v(528, 430, 462))
# garage double door open
s.append('<rect x="300" y="470" width="64" height="20" fill="#3a3d41" stroke="#16181a"/><path d="M300 490L316 470M364 490L348 470" stroke="#8a949c" stroke-width="3"/>')
# roof-less vignette on interior edges
# outside items
s.append(label(272, 92 + 0, '', 1))
# grow plot (outside, right)
s.append('<rect x="780" y="116" width="6" height="1" fill="none"/>')
for r in range(2):
    for c in range(2):
        s.append(planter(790 + c * 120, 520 + r * 46, 112, 36, stages=[(1, 2, 3), (3, 3, 2)][r] if c == 0 else [(2, 3, 3), (0, 1, 2)][r]))
s.append(sprinkler(902, 551, True))
# fence around yard
s.append('<rect x="70" y="60" width="860" height="520" fill="none" stroke="#2b2d30" stroke-width="2" stroke-dasharray="2 8" stroke-linecap="round"/>')
s.append('<rect x="70" y="60" width="860" height="520" fill="none" stroke="#9aa1a8" stroke-width="1" opacity=".5"/>')
for (px, py) in [(70, 60), (930, 60), (70, 580), (930, 580)]:
    s.append(f'<circle cx="{px}" cy="{py}" r="4" fill="#6a7077" stroke="#1d1f22"/>')
s.append('<path d="M70 580H300M364 580H930" stroke="#9aa1a8" stroke-width="2" opacity=".8"/>')
# yard items
s.append(barrel(104, 140, '#5b6f87')); s.append(barrel(126, 158, '#6a6f75')); s.append(crate(98, 190, 26, 8)); s.append(crate(104, 220, 28, -4))
# vehicles
s.append(truck(330, 540, 90, '#d9d6cc', '#3f6e9c', 'SUDS&amp;DUDS').replace('rotate(90)', 'rotate(90)'))
s.append(car_police(640, 700, 180))
s.append('<circle cx="640" cy="700" r="140" fill="#4a8dff" opacity=".05" stroke="#4a8dff" stroke-opacity=".5" stroke-dasharray="4 6"/>')
# pawns inside
s.append(pawn(190, 170, '#e0b48a', '#c07a30', '#d8cba5', '#8a7f5a', None, 'wrench'))
s.append(label(190, 203, 'Maya', 11))
s.append(pawn(360, 300, '#8a5a3a', '#14100c', '#3c6ea0', '#274a6e', None, 'box'))
s.append(label(360, 332, 'Rio', 11))
s.append(pawn(330, 420, '#d8aa80', '#222', '#8a6a3a', '#5a4220', None, 'box'))
s.append(label(330, 452, 'Dev', 11))
s.append(pawn(580, 280, '#e8c8a0', '#6a4a20', '#6a8a6a', '#3a5a3a', None, None, 1.3))
s.append(label(580, 312, 'Tess  (resting)', 10, '#c8e0c8'))
# guard w/ gun at garage
s.append(pawn(272, 520, '#d8aa80', '#222', '#27303a', '#444d57', 'cap', 'gun'))
s.append(label(272, 552, 'Guard', 10, '#ffd7a0'))
# selection bracket on Maya
bx, by, bw, bh = 168, 140, 44, 54
s.append(f'<g stroke="#fff" stroke-width="2.4" fill="none" stroke-linecap="square"><path d="M{bx} {by+10}V{by}H{bx+10}M{bx+bw-10} {by}H{bx+bw}V{by+10}M{bx+bw} {by+bh-10}V{by+bh}H{bx+bw-10}M{bx+10} {by+bh}H{bx}V{by+bh-10}"/></g>')
s.append(label(190, 134, 'Cooking batch…', 10, '#ffe9a0'))
# rival gang + farmer approaching from right
s.append('<rect x="880" y="190" width="6" height="1" fill="none"/>')
s.append(barrel(1060, 330, '#6a6f75', True))
s.append(pawn(990, 280, '#d8aa80', '#111', '#8a2a26', '#5a1816', 'bandana', 'bat'))
s.append(pawn(1040, 300, '#8a5a3a', '#111', '#222', '#111', 'bandana', 'bat'))
s.append(pawn(1020, 250, '#e8c8a0', '#6a4a20', '#8a2a26', '#5a1816', 'bandana', 'bat'))
s.append(pawn(1090, 270, '#c8946a', '#5a4020', '#6b5a3a', '#4a3e26', 'straw', 'fork'))
s.append(label(1020, 332, 'Vance Crew', 11, '#ff9c94')); s.append(label(1090, 304, 'Farmer Hobbs', 10, '#ffe3a0'))
s.append(alert(1020, 222, '#e04545'))
s.append('<path d="M960 286L840 268" stroke="#e04545" stroke-width="2" stroke-dasharray="6 5" opacity=".75"/><path d="M846 262l-12 5l11 8Z" fill="#e04545"/>')
# dead grass strips, trees
for (tx, ty, tr) in [(1180, 120, 34), (1230, 180, 28), (950, 640, 0), (1210, 500, 30), (40, 300, 26), (30, 420, 22)]:
    if tr:
        s.append(f'<circle cx="{tx+6}" cy="{ty+8}" r="{tr}" fill="#000" opacity=".3"/><circle cx="{tx}" cy="{ty}" r="{tr}" fill="#3e6a2a" stroke="#244018"/><circle cx="{tx-7}" cy="{ty-6}" r="{tr*.6:.0f}" fill="#4f8236"/><circle cx="{tx+8}" cy="{ty+5}" r="{tr*.45:.0f}" fill="#356022"/>')
# a civilian bystander and a dog? skip. grain
s.append('<rect width="1280" height="800" filter="url(#grain)" opacity=".16" style="mix-blend-mode:multiply"/>')
s.append('</svg>')
svg = ''.join(s)

RW = 'background:linear-gradient(#3a3a3a,#2a2a2a);border:1px solid #111;box-shadow:inset 0 0 0 1px #5a5a5a,0 3px 8px rgba(0,0,0,.5);'


def portrait(name, skin, hair, mood, sel=False):
    ring = '#fff' if sel else '#111'
    return (f'<div style="width:62px;text-align:center"><div style="width:52px;height:52px;margin:0 auto;border-radius:3px;background:#4b5a3a;border:2px solid {ring};position:relative;overflow:hidden">'
            f'<svg width="48" height="48" viewBox="-14 -14 28 28"><ellipse cx="0" cy="12" rx="12" ry="7" fill="#3c6ea0"/><circle cx="0" cy="0" r="9" fill="{skin}" stroke="#111"/><path d="M-9 0A9 9 0 0 1 9 0Q4 -5 0 -4 Q-4 -5 -9 0Z" fill="{hair}" stroke="#111" stroke-width=".8"/><circle cx="-3.2" cy="2" r="1" fill="#111"/><circle cx="3.2" cy="2" r="1" fill="#111"/></svg>'
            f'<div style="position:absolute;left:0;right:0;bottom:0;height:5px;background:#111"><div style="width:{mood}%;height:5px;background:{"#7bd47b" if mood>60 else "#e0b040"}"></div></div></div>'
            f'<div style="font-size:11px;margin-top:2px;color:#f2eee2;text-shadow:0 1px 2px #000">{name}</div></div>')


hud = f'''
<div style="position:absolute;left:50%;transform:translateX(-50%);top:6px;display:flex;gap:6px;padding:4px 8px">{portrait('Maya','#e0b48a','#c07a30',82,True)}{portrait('Rio','#8a5a3a','#14100c',64)}{portrait('Dev','#d8aa80','#222',71)}{portrait('Tess','#e8c8a0','#6a4a20',90)}</div>
<div style="position:absolute;right:10px;top:8px;{RW}padding:6px 12px;font-size:12px;text-align:right;line-height:1.4"><b style="font-size:14px">Day 14 · 23:40</b><br><span style="color:#9ec7e8">Light rain</span> · 9°C<br><span style="color:#ffb347">Heat: Elevated</span> · $48,210</div>
<div style="position:absolute;left:10px;top:8px;{RW}padding:6px 12px;font-size:12px;line-height:1.5"><b>Syndicate</b> · Eastside block<br><span style="color:#cfcbc3">Crew 4/5 · Rivals nearby: 2 groups</span></div>
<div style="position:absolute;left:10px;bottom:46px;width:300px;{RW}padding:10px 12px;font-size:12px;line-height:1.45">
<div style="display:flex;justify-content:space-between;align-items:baseline"><b style="font-size:15px">Maya "Fixer" Okafor</b><span style="color:#aaa">Chemist</span></div>
<div style="color:#cfcbc3;margin-bottom:6px">Cooking batch · 14 of 20 · working hard</div>
<div style="display:grid;grid-template-columns:70px 1fr;gap:4px 8px;align-items:center">
<span>Mood</span><div style="height:8px;background:#111"><div style="width:82%;height:8px;background:#7bd47b"></div></div>
<span>Rest</span><div style="height:8px;background:#111"><div style="width:48%;height:8px;background:#e0b040"></div></div>
<span>Food</span><div style="height:8px;background:#111"><div style="width:66%;height:8px;background:#7bd47b"></div></div>
<span>Nerves</span><div style="height:8px;background:#111"><div style="width:30%;height:8px;background:#d9534a"></div></div>
</div></div>
<div style="position:absolute;left:0;right:0;bottom:0;height:36px;background:linear-gradient(#444,#2b2b2b);border-top:1px solid #111;box-shadow:inset 0 1px 0 #666;display:flex;gap:2px;padding:4px 8px;box-sizing:border-box;font-size:12px">
{''.join(f'<div style="{RW}padding:0 16px;display:flex;align-items:center;min-width:64px;justify-content:center">{t}</div>' for t in ['Architect','Orders','Jobs','Market','Crew','Heat','Map','Log'])}
<div style="margin-left:auto;display:flex;gap:2px"><div style="{RW}padding:0 10px;display:flex;align-items:center">❚❚</div><div style="{RW}padding:0 10px;display:flex;align-items:center;color:#fff">▶</div><div style="{RW}padding:0 10px;display:flex;align-items:center">▶▶</div><div style="{RW}padding:0 10px;display:flex;align-items:center">▶▶▶</div></div>
</div>
'''
open('/tmp/claude-0/s/183111685577/scratchpad/art/project/Colony.dc.html', 'w').write(wrap('Colony view', svg, extra_html=hud))
print(len(svg))
