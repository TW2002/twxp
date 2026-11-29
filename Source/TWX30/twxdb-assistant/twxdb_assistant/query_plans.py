"""Deterministic, bounded grammar for record/field lookups and numeric comparisons.

Do not ignore unparsed qualifiers. Unsupported forms go to the schema-guided
planner, with equipment questions rejected rather than accepting a wrong plan.
"""
from __future__ import annotations
import re
from .schema import ROOTS, fields_for, field_name, valid_field
from .executor import PlanError

ENTITY = r'(header|sectors?|planets?|ports?|traders?|ships?|fighters?|mines?|deadends?|users?|players?|vars|variables?)'
ALIASES={'variable':'vars','variables':'vars','var':'vars','header':'header'}
def entity_name(word):return ALIASES.get(word,word if word.endswith('s') else word+'s')
def base(game,entity):return {'v':1,'op':'query','game':game,'entity':entity,'where':[],'aggregate':'rows'}
def field(entity,text):
    name=field_name(entity,re.sub(r'^(?:the|their|its)\s+','',text.strip()))
    if not valid_field(name,fields_for(entity)):raise PlanError(f"Unknown requested field {text!r} for {entity}. Call describe_twxdb_schema for available fields. The requested information has not been obtained.")
    return name

def numeric(text):
    m=re.fullmatch(r'([\d,]+(?:\.\d+)?)\s*(million|billion|thousand|[kmb])?',text.strip())
    if not m:raise PlanError('Invalid numeric quantity')
    value=float(m[1].replace(',',''))*{'million':1e6,'m':1e6,'billion':1e9,'b':1e9,'thousand':1e3,'k':1e3,None:1}[m[2]]
    return int(value) if value.is_integer() else value

PREFIX=r'(?:please\s+)?(?:what (?:is|are|about)|show(?: me)?|get|give me|list|tell me)\s+'
PLANET_COUNTS = dict(zip(
    ('one', 'two', 'three', 'four', 'five', 'six', 'seven', 'eight', 'nine', 'ten'),
    range(1, 11),
))
QUANTITY = r'(?:[0-9]+|' + '|'.join(PLANET_COUNTS) + r')'
SECTOR_REQUEST = re.compile(
    r'(?P<count>how many|(?:give me |tell me )?the number of)|'
    r'(?P<listing>which|what|list|show(?: me)?)'
)
SECTOR_SCOPE = re.compile(
    r'(?P<figged>of my (?:figged )?|my (?:figged )?|figged )?sectors'
    r'(?P<grid> in my grid| that i (?:have )?figged)? '
    r'(?:(?P<subject>do i (?:now )?have)|have|contain|with|hold|holding) (?P<planets>.+)'
)
PLANET_REQUIREMENT = re.compile(
    rf'(?:(?:(?:at least|no fewer than|a minimum of) (?P<minimum>{QUANTITY})'
    rf'|(?P<or_more>{QUANTITY}) or more|(?P<plus>{QUANTITY})\+) )?'
    r"(?:(?:of )?(?P<owner>my personal|my own|my corp(?:oration)?(?:[’']s)?|my|our) )?"
    r'(?:(?:a|an) )?planets?'
    r'(?P<owned> (?:that )?(?:i own|belong to me|belong to my corp(?:oration)?))?'
    r'(?: in(?: them)?| each)?(?: total)?'
)


def planet_sector_plan(game, question):
    request = SECTOR_REQUEST.match(question)
    if not request:
        return None
    scope = SECTOR_SCOPE.fullmatch(question[request.end():].strip())
    if not scope:
        return None
    requirement = PLANET_REQUIREMENT.fullmatch(scope['planets'])
    if not requirement or (requirement['owner'] and requirement['owned']):
        return None
    amount = requirement['minimum'] or requirement['or_more'] or requirement['plus']
    minimum = PLANET_COUNTS.get(amount) or (int(amount) if amount else 1)
    owner = requirement['owner'] or (requirement['owned'] or '').strip() or ('my' if scope['subject'] else '')
    if owner.endswith(('corp', 'corporation', "'s", "’s")) or owner == 'our':
        ownership = 'corp'
    elif owner == 'my personal':
        ownership = 'personal'
    else:
        ownership = 'mine' if owner else 'any'
    return {
        'v': 1, 'op': 'planet_sectors', 'game': game, 'minimum': minimum, 'ownership': ownership,
        'count_only': request['count'] is not None, 'figged_only': bool(scope['figged'] or scope['grid']),
    }


FIGHTER_SECTOR_SCOPE = re.compile(
    r'(?P<my_sectors>my |of my )?sectors'
    r'(?P<of_mine> of mine)? (?:'
    r'(?P<subject>do i|did i|where i|does my corp(?:oration)?|where my corp(?:oration)?) '
    r'(?:currently )?(?:have|had)(?: deployed| with)?|'
    r'(?:currently )?(?:have|had|contain|contained|with|hold|holding)'
    r') '
    r"(?:(?P<owner>my personal|my own|my|our|my corp[’']s|my corporation[’']s) )?"
    r'(?:(?P<comparison>over|more than|at least|less than|under|exactly|just|only) )?'
    r'(?:(?P<quantity>[0-9]+(?:,[0-9]{3})*) )?'
    r'(?:deployed )?fighters?'
    r'(?P<owned> (?:that )?(?:i own|belong to me|belong to my corp(?:oration)?))?'
    r'(?: deployed)?(?: in(?: them)?)?'
)


def fighter_sector_plan(game, question):
    request = SECTOR_REQUEST.match(question)
    if not request:
        return None
    sector_text = question[request.end():].strip()
    fighter_planets = re.fullmatch(
        r'sectors with (?P<quantities>[1-9][0-9]*(?:, [1-9][0-9]*)*,? or [1-9][0-9]*)'
        r' fighters do (?:we|i) (?:now )?have that also have a planet in them',
        sector_text,
    )
    if fighter_planets and request['count']:
        quantities = [int(value) for value in re.findall(r'[0-9]+', fighter_planets['quantities'])]
        return {**base(game, 'fighters'), 'aggregate': 'count', 'ownership': 'mine',
                'with_planet': True, 'where': [{'field': 'qty', 'op': 'in', 'value': quantities}]}
    scope = FIGHTER_SECTOR_SCOPE.fullmatch(sector_text)
    if not scope or (scope['owner'] and scope['owned']) or (scope['comparison'] and not scope['quantity']):
        return None
    subject = scope['subject'] or ''
    owner = scope['owner'] or (scope['owned'] or '').strip()
    if 'corp' in owner or owner == 'our' or (not owner and 'corp' in subject):
        ownership = 'corp'
    elif owner == 'my personal':
        ownership = 'personal'
    else:
        ownership = 'mine' if owner or subject or scope['my_sectors'] or scope['of_mine'] else 'any'
    plan = {
        **base(game, 'fighters'), 'ownership': ownership,
        'where': [{'field': 'qty', 'op': '>', 'value': 0}],
    }
    if scope['quantity']:
        comparison = {'over': '>', 'more than': '>', 'at least': '>=',
                      'less than': '<', 'under': '<'}.get(scope['comparison'], '=')
        plan['where'].append({'field': 'qty', 'op': comparison,
                              'value': int(scope['quantity'].replace(',', ''))})
    if request['count']:
        plan['aggregate'] = 'count'
    else:
        plan.update(select=['sector'], sort=['sector'])
    return plan


def deterministic_plan(game,question):
    q=question.strip().lower().rstrip('?.!').replace(r'\_', '_')
    q=re.sub(r'^using (?:the )?twxdb (?:tool|helper),?\s*','',q)
    qualifier = re.match(r'^in\s+(`[^`]+`|[\w.-]+|this game|the current game)\s*,\s*', q)
    if qualifier:
        named_game = qualifier[1].strip('`')
        if named_game not in ('this game', 'the current game', game.casefold()):
            raise PlanError(f"This query names {named_game}, but the selected game is {game}. Open {named_game} to query it.")
        q = q[qualifier.end():]
    q=re.sub(r'\b(?:in|for|from)\s+`?'+re.escape(game.lower())+r'`?(?:\s+game)?\b','',q)
    q=re.sub(r'\s+',' ',q).strip()
    q=re.sub(r"^what['’]s ", 'what is ', q)
    if re.fullmatch(
        r'how many (?:known |recorded )?sectors'
        r'(?:(?: do i have| are there)?(?: in this game)? with| (?:have|contain))'
        r' (?:known |registered )?planets(?: in them)?',
        q,
    ):
        plan = base(game, 'sectors')
        plan.update(where=[{'field': 'planet_count', 'op': '>', 'value': 0}], aggregate='count')
        return plan
    planet_sectors = planet_sector_plan(game, q)
    if planet_sectors is not None:
        return planet_sectors
    fighter_sectors = fighter_sector_plan(game, q)
    if fighter_sectors is not None:
        return fighter_sectors
    upgraded_ports = re.fullmatch(
        r'(are there|do (?:we|i) have|does (?:this|the) game have|any|how many)'
        r' (?:any )?(?:known |recorded )?upgraded ports(?: are there| do (?:i|we) have)?'
        r'(?: in (?:this|the current) game)?',
        q,
    )
    if upgraded_ports:
        return {'v': 1, 'op': 'upgraded_ports', 'game': game, 'exists': upgraded_ports[1] != 'how many'}
    upgraded_market = re.fullmatch(
        r'(?P<count>how many|list|which|show me) upgraded '
        r'(?P<product>fuel ore|ore|fuel|org(?:anics)?|equ(?:ipment)?) '
        r'(?P<action>buyers|sellers)(?: are there| do (?:i|we) have)?'
        r'(?: \((?P<comparison>more than|at least) (?P<quantity>[0-9]+(?:,[0-9]{3})*) (?:units|product)\))?'
        r'(?P<list> and (?:can you )?(?:give me|show me) the list)?',
        q,
    )
    if upgraded_market:
        product = field('planets', upgraded_market['product'])
        quantity = upgraded_market['quantity']
        plan = {'v': 1, 'op': 'upgraded_ports', 'game': game, 'product': product,
                'buy': upgraded_market['action'] == 'buyers',
                'list': bool(upgraded_market['list']) or upgraded_market['count'] != 'how many'}
        if quantity:
            plan['minimum'] = int(quantity.replace(',', '')) + (upgraded_market['comparison'] == 'more than')
        return plan
    if re.fullmatch(r'how many sectors are marked figsec\s*=\s*1 and how many are not', q):
        return {**base(game, 'sectors'), 'aggregate': 'grid_count'}
    if re.fullmatch(r'how many (?:explored sectors(?: are there)?|sectors are explored)(?: in this game)?', q):
        return {**base(game, 'sectors'), 'aggregate': 'count',
                'where': [{'field': 'explored', 'op': '>', 'value': 0}]}
    entity_count = re.fullmatch(
        r'(?:how many|(?:tell me |give me |count )?the number of|count)'
        r' (?:known |recorded )?(ports|planets|sectors|ships|traders|deadends)'
        r'(?: are (?:there|known|recorded|in the (?:saved )?database)'
        r'| (?:do (?:i|we) have|(?:i|we) have)(?: (?:data|records) (?:for|on)| on record)?'
        r'| with (?:saved |recorded )?data| in the (?:saved )?database)?'
        r'(?:(?: are)? in (?:this|the current) game)?'
        r'(?: (?:that |do )?(?:i|we) know about)?',
        q,
    )
    if entity_count:
        plan = base(game, entity_count[1])
        plan['aggregate'] = 'count'
        return plan
    local_count = re.fullmatch(r'how many (planets|traders|ships) (?:are )?in sector\s*#?([0-9]+)', q)
    if local_count:
        return {**base(game, local_count[1]), 'aggregate': 'count',
                'where': [{'field': 'sector', 'value': int(local_count[2])}]}
    if re.fullmatch(r'how many (?:of my |my |figged )sectors(?: (?:are there|do i have))?', q):
        plan = base(game, 'sectors')
        plan.update(aggregate='count', where=[{'field': 'figsec', 'op': 'truthy'}])
        return plan
    landmark = re.fullmatch(r'(?:where is|what sector is) (?:the )?(stardock|rylos|alpha centauri)(?: in)?', q)
    if landmark:
        return {**base(game, 'header'), 'select': [landmark[1].replace(' ', '_')]}
    planet_location = re.fullmatch(r'(?:where is|what sector is) planet\s*#?([0-9]+)(?: in)?', q)
    if planet_location:
        return {**base(game, 'planets'), 'select': ['id', 'sector'],
                'where': [{'field': 'id', 'value': int(planet_location[1])}]}
    warp = re.fullmatch(r'(?:which|what) sectors warp (from|to) sector\s*#?([0-9]+)', q)
    if warp:
        return {**base(game, 'sectors'), 'select': ['sector', 'warps' if warp[1] == 'from' else 'warps_in'],
                'where': [{'field': 'sector', 'value': int(warp[2])}]}
    route = re.fullmatch(
        r"(?:(?:what is|what['’]s) (?:the )?(?:shortest )?(?:route|path)|show(?: me)? (?:the )?(?:route|path)|how many hops)"
        r' from (?:sector\s+#?)?([0-9]+) to (?:sector\s+#?)?([0-9]+|stardock|rylos|alpha centauri|terra)', q,
    )
    if route:
        return {'v': 1, 'op': 'path', 'game': game, 'from': route[1], 'to': route[2].replace(' ', '_')}
    port = re.fullmatch(r'(?:is there a port|what port is|show(?: me)? the port) in sector\s*#?([0-9]+)', q)
    if port:
        return {**base(game, 'ports'), 'select': ['sector', 'name', 'type'],
                'where': [{'field': 'sector', 'value': int(port[1])}]}
    market = re.fullmatch(
        r'does (?:the )?port (?:in sector\s*#?)?([0-9]+) (buy|sell) (fuel ore|organics|equipment)', q)
    if market:
        product = field('planets', market[3])
        return {**base(game, 'ports'), 'select': ['sector', f'buy.{product}'], 'market_action': market[2],
                'where': [{'field': 'sector', 'value': int(market[1])}]}
    deployed = re.fullmatch(r'how many (fighters|armids|limpets) (?:are )?in sector\s*#?([0-9]+)', q)
    if deployed:
        return {**base(game, 'sectors'), 'select': ['sector', f'{deployed[1]}.qty'],
                'where': [{'field': 'sector', 'value': int(deployed[2])}]}
    if re.fullmatch(r'how many (?:total )?sectors (?:are in the universe|are in this universe|does this universe have)', q):
        return {**base(game, 'header'), 'select': ['sectors']}
    # Match the complete request: never discard extra filters or an unknown
    # expansion of the acronym. MSL membership is the saved MSLSEC marker.
    msl=r'(?:msls?|major space lanes?)'
    if (re.fullmatch(PREFIX+r'(?:a list of\s+)?(?:(?:all|the|every known)\s+)?'+msl+r'\s+sectors?',q)
        or re.fullmatch(PREFIX+r'(?:a list of\s+)?(?:(?:all|the)\s+)?sectors\s+(?:(?:that are|which are)\s+)?(?:in|marked)\s+'+msl,q)
        or re.fullmatch(r'(?:which|what) sectors are (?:in|marked)\s+'+msl,q)):
        p=base(game,'sectors')
        p.update(where=[{'field':'mslsec','op':'truthy'}],select=['sector'],sort=['sector'])
        return p
    m=re.fullmatch(r'how (?:much|many)\s+(.+?)\s+(?:(?:is|are)(?: there)?\s+)?(?:on|in|at)\s+(?:the\s+)?'+ENTITY+r'\s+(?:(?:id|number)\s*|#\s*)?(\d+)',q)
    if m:q=f'what is {m[1]} for {m[2]} {m[3]}'
    # List records before parsing field projections such as "owner in sector 42".
    m=re.fullmatch(PREFIX+r'(?:(?:all|the)\s+)?'+ENTITY+r'(?:\s+in sector\s+#?(\d+))?',q)
    if m:
        p=base(game,entity_name(m[1]))
        summary_fields = {
            'sectors': ['sector'], 'ports': ['sector', 'name', 'type'], 'planets': ['id', 'name', 'sector'],
            'ships': ['sector', 'name', 'type', 'owner'], 'traders': ['sector', 'name', 'type'],
        }
        if p['entity'] in summary_fields:
            p['select'] = summary_fields[p['entity']]
        if m[2]:p['where']=[{'field':'sector','op':'=','value':int(m[2])}]
        return p
    # A complete record exposes every field, including nested objects and lists.
    m=re.fullmatch(PREFIX+r'(?:(?:all (?:fields|values|columns|details|information)|everything)(?:\s+(?:for|about|of))?\s+)?(?:the\s+)?'+ENTITY+r'\s+(?:(?:with\s+)?(?:id|number)\s*|#\s*)?(\d+)',q)
    if m:
        entity=entity_name(m[1]);p=base(game,entity)
        if entity not in ('planets','sectors','ports','fighters','mines'):raise PlanError('This entity is identified by sector and index or name, not a global numeric ID. Use the schema and query_twxdb_records.')
        p['where']=[{'field':'id' if entity=='planets' else 'sector','op':'=','value':int(m[2])}];return p
    # Any documented field of a numbered entity, not just equipment.
    m=re.fullmatch(PREFIX+r'(?:the\s+)?(.+?)\s+(?:for|of|on|in)\s+(?:the\s+)?'+ENTITY+r'\s+(?:(?:with\s+)?(?:id|number)\s*|#\s*)?(\d+)(?:\s+on ?board)?',q)
    if m:
        requested,word,number=m.groups();entity=entity_name(word);p=base(game,entity)
        if entity not in ('planets','sectors','ports','fighters','mines'):raise PlanError('Use sector and index or name for this entity; use query_twxdb_records.')
        identity='id' if entity=='planets' else 'sector';p['where']=[{'field':identity,'op':'=','value':int(number)}]
        if requested not in ('all fields','all columns','all values','all details','everything'):
            requested=re.sub(r'\s+on ?board$','',requested)
            columns=[field(entity,f) for f in re.split(r',\s*|\s+and\s+',requested)]
            p['select']=list(dict.fromkeys([identity,'sector']+columns))
        return p
    m=re.fullmatch(PREFIX+r'(?:the\s+)?(.+?)\s+(?:for|of|on|in)\s+(?:the\s+)?'+ENTITY+r'(?:\s+in sector\s+#?(\d+))?',q)
    if m:
        requested,word,sector=m.groups();entity=entity_name(word);p=base(game,entity)
        if sector:p['where']=[{'field':'sector','op':'=','value':int(sector)}]
        if requested not in ('all fields','all columns','all values','all details','everything'):
            p['select']=[field(entity,f) for f in re.split(r',\s*|\s+and\s+',requested)]
        return p
    # Largest/smallest observed value, preserving unknown (-1) as unknown.
    m=re.fullmatch(r'(?:which|what)\s+'+ENTITY+r'\s+(?:has|with)\s+(?:the\s+)?(most|highest|largest|least|lowest|smallest)(?:\s+(?:amount|count)\s+of)?\s+(.+?)(?:\s+on ?board)?',q)
    if m:
        entity=entity_name(m[1]);column=field(entity,m[3]);p=base(game,entity)
        p.update(select=list(dict.fromkeys([c for c in ('id','name','sector') if c in ROOTS[entity].split()]+[column])),where=[{'field':column,'op':'>=','value':0}],sort=[{'field':column,'direction':'asc' if m[2] in ('least','lowest','smallest') else 'desc'}],limit=1);return p
    # Planet resource threshold, optionally returning a unique sector list.
    op=r'(more than|greater than|over|at least|less than|under|at most|>=|<=|>|<|=)'
    number=r'([\d,]+(?:\.\d+)?\s*(?:million|billion|thousand|[kmb])?)'
    m=re.fullmatch(r'(?:show(?: me)?|give me|list|tell me what)\s+(?:a list of\s+)?(?:the\s+)?(sectors|planets)(?:\s+that (?:have|contain))?(?:\s+with)?(?:\s+planets(?:\s+with)?)?\s+'+op+r'\s*'+number+r'\s+(equipment|equ|equip|fuel|fuel ore|organics|org)(?:\s+on ?board|\s+on any planet)?',q)
    if m:
        target,comparison,amount,product=m.groups();p=base(game,'planets')
        p['where']=[{'field':field('planets',product),'op':{'more than':'>','greater than':'>','over':'>','at least':'>=','less than':'<','under':'<','at most':'<='}.get(comparison,comparison),'value':numeric(amount)},{'field':field('planets',product),'op':'>=','value':0}]
        p.update(select=['sector'] if target=='sectors' else ['id','sector',field('planets',product)],sort=['sector','id'],distinct=target=='sectors');return p
    m=re.fullmatch(PREFIX+r'(?:all\s+)?'+ENTITY+r'\s+(?:where|with)\s+([\w. ]+?)\s*(>=|<=|!=|=|>|<|contains)\s*(.+)',q)
    if m:
        entity=entity_name(m[1]);column=field(entity,m[2]);value=m[4]
        import json
        if value.startswith(('"',"'")):
            quoted=re.findall(r'[\"\'](.+?)[\"\']',question)
            if not quoted:raise PlanError('Unterminated quoted value')
            value=quoted[-1]
        else:
            try:value=json.loads(value)
            except ValueError:
                try:value=numeric(value)
                except PlanError:raise PlanError('Use a quoted string or a numeric/boolean/null value for the filter; compound filters require query_twxdb_records.')
        p=base(game,entity);p['where']=[{'field':column,'op':m[3],'value':value}];return p
    # Generic typed record access in natural language, including named records.
    m=re.fullmatch(PREFIX+r'(?:all\s+)?'+ENTITY+r'\s+(?:named|with name)\s+[\"\'](.+)[\"\']',q)
    if m:
        p=base(game,entity_name(m[1]));p['where']=[{'field':'name','op':'=','value':re.findall(r'[\"\'](.+?)[\"\']',question)[-1]}];return p
    return None

def validate_question_plan(game,question,plan):
    if not plan.get('game'):raise PlanError(f'Planner omitted the game; expected {game!r}. No query was executed.')
    if plan.get('game')!=game:raise PlanError(f'Planner game mismatch: expected {game!r}, received {plan.get("game")!r}. No query was executed.')
    operation = plan.get('op', 'query')
    if operation == 'unsupported':
        return plan
    if operation not in ('query', 'path', 'planet_sectors'):
        raise PlanError("I couldn't reliably turn that into a database query. Try asking for the records or count you need.")
    if plan.get('op') == 'planet_sectors' and deterministic_plan(game, question) is None:
        raise PlanError('The request does not specify a supported planet count per sector.')

    entity=plan.get('entity')
    if plan.get('op')!='query' or entity not in ROOTS:return plan
    # Reject semantic omissions as well as invalid column names. A syntactically
    # valid plan is not evidence that the requested field/record was queried.
    q=question.lower()
    where=plan.get('where',[])
    reference=re.search(r'\bplanet\s+(?:(?:with\s+)?(?:id|number)\s*|#\s*)?(\d+)\b',q)
    if reference and (entity!='planets' or not any(c.get('field')=='id' and ((c.get('op','=')=='=' and c.get('value')==int(reference[1])) or (c.get('op')=='in' and int(reference[1]) in c.get('value',[]))) for c in where)):
        raise PlanError('Planner did not select the requested planet ID. No query was executed. Use query_twxdb_records with the documented id field.')
    columns=plan.get('select')
    if columns:
        selected={field_name(entity,c) for c in columns}
        requested=set()
        # Entity names and identity words are not requested measurements.
        candidates=set(ROOTS[entity].split())-{'entity','id','sector','name','type','class','game','index','sources','path','note','number','port','ships','traders','vars'}
        from .schema import ALIASES
        candidates.update(ALIASES)
        for phrase in candidates:
            if re.search(r'(?<![\w.])'+re.escape(phrase.replace('_',' '))+r'(?![\w.])',q) or re.search(r'(?<![\w.])'+re.escape(phrase)+r'(?![\w.])',q):
                name=field_name(entity,phrase)
                if valid_field(name,fields_for(entity)):requested.add(name)
        referenced={field_name(entity,c.get('field','')) for c in where}
        if plan.get('aggregate') in ('count','sum','group_count'):selected|=referenced|{plan.get('aggregate_field'),plan.get('group_by')}
        missing=requested-selected
        if missing:raise PlanError('Planner omitted requested fields: '+', '.join(sorted(missing))+'. No answer was obtained; use query_twxdb_records with these fields.')
    if re.search(r'\bplanet',q) and re.search(r'\b(equipment|equip|equ)\b',q):
        # Complex planet-resource phrasing must not be guessed by the tiny model.
        raise PlanError('This planet equipment question could not be translated reliably. Information was not obtained. Use query_twxdb_records with entity=planets and field=equ. Do not retry paraphrases.')
    return plan
