import json,re,sys,io
cat=open('s9tools/catalog_muun.cs',encoding='utf-16' if open('s9tools/catalog_muun.cs','rb').read(2) in (b'\xff\xfe',b'\xfe\xff') else 'utf-8-sig').read()
def block(name):
    s=cat.index(name+' { get; } =')
    e=cat.index('];',s)
    rows=[]
    for m in re.finditer(r'new\((.*?)\),?\s*\n',cat[s:e]):
        parts=[p.strip() for p in re.split(r',(?=(?:[^"]*"[^"]*")*[^"]*$)',m.group(1))]
        rows.append([int(p) if re.fullmatch(r'-?\d+',p) else p.strip('"') for p in parts])
    return rows
J=lambda n: json.load(open('s9data/%s.json'%n,encoding='utf-8'))
out=[]
P=lambda *a: out.append(' '.join(str(x) for x in a))
# Muuns
cm={r[0]:r for r in block('Muuns')}
for c in J('MuunInfo'):
    r=cm.get(c['index'])
    if not r: P('MUUN missing in PR', c); continue
    g,n=map(int,c['item'].split('/'))
    ev=c['evolution_item']; eg,en=(-1,-1) if ev=='-' else tuple(map(int,ev.split('/')))
    pairs=[('ItemGroup/Number',(r[1],r[2]),(g,n)),('MuunType',r[3],c['muun_type']),('MaxRank',r[4],c['rank']),('OptionIndex',r[5],c['option_index']),
           ('AddOptionType',r[6],c['add_option_type']),('AddOptionValue',r[7],c['add_option_value']),('Evolution',(r[8],r[9]),(eg,en)),('SkillDelayMs',r[10],c['skill_delay_ms?'])]
    for f,a,b in pairs:
        if a!=b: P('MUUN',c['index'],r[11],f,'PR=',a,'client=',b)
    if r[11].replace(' (Evolved)','')!=c['name'].replace(' (Evolved)',''): P('MUUN-NAME',c['index'],'PR=',r[11],'client=',c['name'])
P('muun rows client',len(J('MuunInfo')),'PR',len(cm), 'PR-only', sorted(set(cm)-{c['index'] for c in J('MuunInfo')}))
co={r[0]:r for r in block('MuunOptions')}
for c in J('MuunOption_eng'):
    r=co.get(c['index'])
    if not r: P('MOPT missing',c['index']); continue
    pairs=[('OptionType',r[1],c['option_type']),('ValueEvolved',r[2],c['value_evolved_or_lv0']),('Lv1',r[3],c['lv1']),('Lv2',r[4],c['lv2']),('Lv3',r[5],c['lv3']),('Lv4',r[6],c['lv4']),('Lv5',r[7],c['lv5']),
           ('ConditionType',r[8],c['condition_type']),('ConditionValue1',r[9],c['condition_value1']),('ConditionValue2',r[10],c['condition_value2']),('Text',r[11],c['text'])]
    for f,a,b in pairs:
        if a!=b: P('MOPT',c['index'],f,'PR=',a,'client=',b)
P('muun option rows client',len(J('MuunOption_eng')),'PR',len(co))
# Pentagrams
cp={r[1]:r for r in block('Pentagrams')}
for c in J('PentagramOption_eng_items'):
    r=cp.get(c['number'])
    for f,a,b in [('Grade',r[2],c['grade']),('OptionNum1',r[3],c['option1']),('OptionNum2',r[4],c['option2']),('OptionNum3',r[5],c['option3'])]:
        if a!=b: P('PENTA',c['number'],f,'PR=',a,'client=',b)
# Errtel options
ce={r[0]:r for r in block('ErrtelOptions')}
interp=[]
for c in J('PentagramJewelOptionValue_eng'):
    r=ce.get(c['index'])
    if not r: P('ERRTEL missing in PR',c['index']); continue
    g,n=map(int,c['item'].split('/')); v=c['values_lv0_10']
    for f,a,b in [('Item',(r[1],r[2]),(g,n)),('Rank',r[3],c['rank']),('OptionNum',r[4],c['option_num']),('OptionRate',r[5],c['option_rate']),('Lv0',r[6],v[0]),('Lv5',r[7],v[5]),('Lv10',r[8],v[10]),('Text',r[9],c['text'])]:
        if a!=b: P('ERRTEL',c['index'],f,'PR=',a,'client=',b)
    lin=[ (r[6]+(r[7]-r[6])*l//5) if l<=5 else (r[7]+(r[8]-r[7])*(l-5)//5) for l in range(11)]
    bad=[(l,lin[l],v[l]) for l in range(11) if lin[l]!=v[l]]
    if bad: interp.append((c['index'],c['text'],bad))
P('errtel rows client',len(J('PentagramJewelOptionValue_eng')),'PR',len(ce))
P('INTERP mismatches (index, text, [(level, PR linear, client)])')
for x in interp: P(' ',x)
open('s9data/compare_output.txt','w',encoding='utf-8').write('\n'.join(out))
print('\n'.join(out))
