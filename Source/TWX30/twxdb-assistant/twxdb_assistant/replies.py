"""Render saved game answers for the MTC conversation panel."""
from __future__ import annotations

import json
from typing import Any

DISPLAY_LIMIT = 30
LABELS = {
    'equ': 'equipment', 'org': 'organics', 'fuel': 'fuel ore',
    'fighters.qty': 'fighters', 'fighter_qty': 'fighters',
    'armids.qty': 'armid mines', 'limpets.qty': 'limpet mines',
    'navhaz': 'navigation hazard', 'equ_colonists': 'equipment colonists',
    'org_colonists': 'organics colonists', 'fuel_colonists': 'fuel ore colonists',
    'warps': 'outgoing warps', 'warps_in': 'incoming warps', 'level': 'citadel level',
}
LANDMARKS = {'stardock': 'StarDock', 'rylos': 'Rylos', 'alpha_centauri': 'Alpha Centauri'}


def label(field: str) -> str:
    item = field.removeprefix('port.amount.').removeprefix('amount.')
    return LABELS.get(item, item.replace('_', ' '))


def display(value: Any) -> str:
    if isinstance(value, bool):
        return 'yes' if value else 'no'
    if value is None or value == -1 or (isinstance(value, str) and not value.strip()):
        return 'not recorded'
    if isinstance(value, int):
        return f'{value:,}'
    if isinstance(value, list):
        return ', '.join(map(display, value)) if value else 'none recorded'
    if isinstance(value, dict):
        return ', '.join(f'{label(key)} {display(item)}' for key, item in value.items())
    return str(value)


def single_filter(plan: dict) -> dict:
    filters = plan.get('where', [])
    return filters[0] if len(filters) == 1 else {}


def count_text(plan: dict, entity: str, count: int) -> str:
    condition = single_filter(plan)
    noun = entity.removesuffix('s') if count == 1 else entity
    if entity == 'vars':
        noun = 'variable' if count == 1 else 'variables'
    if entity == 'header':
        noun = 'header record' if count == 1 else 'header records'
    if entity == 'sectors' and not (plan.get('source_list') or plan.get('neighbor')):
        if condition.get('field') == 'planet_count' and condition.get('op') == '>' and condition.get('value') == 0:
            if count == 0:
                return 'You have no sectors with planets in them.'
            if count == 1:
                return 'You have 1 sector with planets in it.'
            return f'You have {count:,} sectors with planets in them.'
        if condition.get('field') == 'figsec' and condition.get('op') == 'truthy':
            return f'You have {count:,} recorded figged {noun}.'
        if condition.get('field') == 'explored' and condition.get('op') == '>':
            return f'The saved database shows {count:,} explored {noun}.'
    if condition.get('field') == 'sector' and condition.get('op', '=') == '=':
        return f"Sector {condition['value']} has {count:,} recorded {noun}."
    if plan.get('where') == [] and not (plan.get('source_list') or plan.get('neighbor')):
        return f'The saved database has {count:,} recorded {noun}.'
    return f'Found {count:,} matching {noun}.'


def fighter_sectors_text(plan: dict, answer: dict) -> str:
    total = answer.get('total_count', answer['count'])
    result = answer['result']
    fighters = {
        'personal': 'your personal fighters',
        'corp': 'your corporation’s fighters',
        'mine': 'your personal or corporate fighters',
        'any': 'fighters',
    }[plan['ownership']]
    sectors = 'sector' if total == 1 else 'sectors'
    comparisons = {'>': 'more than', '>=': 'at least', '<': 'less than', '=': 'exactly'}
    quantity = next((condition for condition in plan.get('where', [])
                     if condition.get('field') == 'qty' and condition.get('op') in comparisons
                     and type(condition.get('value')) is int and condition['value'] != 0), None)
    qualifiers = []
    if quantity:
        qualifiers.append(f"{comparisons[quantity['op']]} {quantity['value']:,} deployed")
    if plan.get('with_planet') is True:
        qualifiers.append('a recorded planet')
    suffix = ' with ' + ' and '.join(qualifiers) if qualifiers else ''
    lines = [f'The saved database shows {fighters} in {total:,} {sectors}{suffix}.']
    if isinstance(result, list):
        lines.extend(f"Sector {row['sector']}." for row in result[:DISPLAY_LIMIT])
        shown = min(len(result), DISPLAY_LIMIT)
        if shown < total:
            lines.append(f'Showing {shown:,} of {total:,} matching sectors.')
    if answer.get('ownership_context_incomplete'):
        lines.append('Some named fighter owners could not be matched without your trader name or corporation.')
    return '\n'.join(lines)


def planet_sectors_text(answer: dict) -> str:
    minimum, total = answer['minimum'], answer['total_count']
    planets = {
        'mine': 'of your personal or corporate planets', 'personal': 'of your personal planets',
        'corp': "of your corporation's planets",
    }.get(answer['ownership'], 'planet' if minimum == 1 else 'planets')
    sector = 'figged sector' if answer.get('figged_only') else 'sector'
    noun = sector if total == 1 else sector + 's'
    amount = f'{total:,}' if total else 'no'
    lines = [f'The saved database shows {amount} {noun} with at least {minimum:,} {planets}.']
    rows = answer['result']
    if isinstance(rows, list):
        for row in rows[:DISPLAY_LIMIT]:
            count = row['planet_count']
            planets = 'planet' if count == 1 else 'planets'
            lines.append(f"Sector {row['sector']} has {count:,} matching {planets}.")
        shown = min(len(rows), DISPLAY_LIMIT)
        if shown < total:
            lines.append(f'Showing {shown:,} of {total:,} matching sectors.')
    if answer.get('ownership_context_incomplete'):
        lines.append('Named claims can be counted when MTC knows your current trader and corporation.')
    return '\n'.join(lines)


def row_text(plan: dict, entity: str, row: dict) -> str:
    sector, name = row.get('sector'), row.get('name')
    fields = {
        key: value for key, value in row.items()
        if key not in ('entity', 'id', 'sector')
        and not (entity == 'header' and key in ('password', 'login_name', 'login_script', 'path'))
    }
    subject = f'Sector {sector}' if sector is not None else 'Record'
    if entity == 'planets' and 'id' in row:
        subject = f"Planet #{row['id']}"
        if name:
            subject += f' ({name})'
        fields.pop('name', None)
        if not fields:
            return f'{subject} is in sector {sector}.' if sector else f'{subject} has no recorded sector.'
    if entity in ('ports', 'ships', 'traders') and 'entity' not in row and name and row.get('type') and sector:
        kind = row['type']
        if entity == 'ports':
            return f'Sector {sector} has a {kind} port named {name}.'
        if entity == 'ships' and row.get('owner'):
            return f"{name}, a {kind} owned by {row['owner']}, is recorded in sector {sector}."
        return f'{name} is recorded in sector {sector} in a {kind}.'

    if len(fields) == 1:
        field, value = next(iter(fields.items()))
        formatted = display(value)
        if entity == 'header':
            if landmark := LANDMARKS.get(field):
                if isinstance(value, int) and value > 0:
                    return f'{landmark} is in sector {value}.'
                return f'The location of {landmark} is missing from the saved database.'
            if field == 'sectors':
                return f'There are {formatted} sectors in this universe.'
        if entity == 'planets' and 'id' in row:
            if formatted == 'not recorded':
                return f'The saved database has no recorded value for {label(field)} on planet #{row["id"]}.'
            if field == 'treasury':
                return f'{subject} has {formatted} credits in its citadel treasury.'
            if field == 'level':
                return f'{subject} has a level {formatted} citadel.'
            if field == 'shielded':
                return f'{subject} is {"shielded" if value else "unshielded"}.'
            if field in ('fuel', 'org', 'equ'):
                return f'{subject} has {formatted} units of {label(field)}.'
            if field in ('fighters', 'equ_colonists', 'org_colonists', 'fuel_colonists'):
                return f'{subject} has {formatted} {label(field)}.'
        if sector is not None:
            if field in ('warps', 'warps_in'):
                direction = 'Outgoing warps from' if field == 'warps' else 'Incoming warps to'
                warps = ', '.join(map(str, value)) if value else 'none recorded'
                return f'{direction} sector {sector}: {warps}.'
            if field in ('fighters.qty', 'fighter_qty', 'armids.qty', 'limpets.qty') and formatted != 'not recorded':
                return f'Sector {sector} has {formatted} {label(field)}.'
            if field == 'planet_count':
                return f'Sector {sector} has {formatted} recorded {"planet" if value == 1 else "planets"}.'
            if field == 'density':
                return f'The recorded density in sector {sector} is {formatted}.'
            if field == 'navhaz' and formatted != 'not recorded':
                return f'The recorded navigation hazard in sector {sector} is {formatted}%.'
            if field.startswith('amount.') and formatted != 'not recorded':
                return f'The port in sector {sector} has a recorded quantity of {formatted} units of {label(field)}.'
            if field in ('buy.fuel', 'buy.org', 'buy.equ'):
                product = label(field.removeprefix('buy.'))
                if not isinstance(value, bool):
                    return f'The saved database has no trading direction for {product} at the port in sector {sector}.'
                action = 'buy' if value else 'sell'
                prefix = ''
                if requested := plan.get('market_action'):
                    prefix = 'Yes. ' if requested == action else 'No. '
                return f'{prefix}The port in sector {sector} {action}s {product}.'
    if not fields:
        return f'{subject}.'
    return f'{subject} — ' + ', '.join(f'{label(key)}: {display(value)}' for key, value in fields.items()) + '.'


def rows_text(plan: dict, answer: dict, rows: list) -> str:
    entity = answer.get('entity', 'records')
    if entity == 'planets' and plan.get('distinct') and plan.get('select') == ['sector']:
        entity = 'sectors'
    if not rows:
        condition = single_filter(plan)
        if condition.get('op', '=') == '=' and isinstance(key := condition.get('value'), int):
            if condition.get('field') == 'sector':
                if entity == 'ports':
                    return f'The saved database shows no port in sector {key}.'
                return f'The saved database has no matching {entity} in sector {key}.'
            if condition.get('field') == 'id' and entity == 'planets':
                return f'Planet #{key} is missing from the saved database.'
        return f'The saved database has no matching {entity}.'
    total = answer.get('total_count', len(rows))
    lines = [f'The saved database shows {total:,} matching {entity}.'] if total > 1 else []
    for row in rows[:DISPLAY_LIMIT]:
        lines.append(row_text(plan, entity, row) if isinstance(row, dict) else display(row) + '.')
    shown = min(len(rows), DISPLAY_LIMIT)
    if shown < total:
        lines.append(f'Showing {shown:,} of {total:,} matching {entity}.')
    return '\n'.join(lines)


def format_answer(plan: dict, answer: dict, saved: dict | None = None) -> str:
    operation = answer.get('op')
    result = answer.get('result')
    if operation == 'unsupported':
        return answer.get('reason', 'This question is unsupported.')
    if operation == 'planet_sectors':
        text = planet_sectors_text(answer)
    elif operation == 'upgraded_ports':
        threshold = answer['capacity_threshold']
        total = answer['count']
        ports = 'port' if total == 1 else 'ports'
        count = f'{total:,}' if total else 'no'
        prefix = 'Yes. ' if plan.get('exists') and total else ''
        product = plan.get('product')
        market = 'in one or more commodities'
        if product:
            action = 'buying' if plan['buy'] else 'selling'
            market = f'for {action} {label(product)}'
        text = (f'{prefix}The saved database shows {count} active trading {ports} '
                f'with an estimated capacity of at least {threshold:,} units {market}.')
        unknown = answer['unknown_count']
        if unknown:
            suffix = 'port' if unknown == 1 else 'ports'
            text += f' Capacity data is incomplete for {unknown:,} other eligible {suffix}.'
        if isinstance(result, list) and result:
            shown = result[:DISPLAY_LIMIT]
            text += '\nSectors: ' + ', '.join(map(str, shown)) + '.'
            if len(shown) < total:
                text += f' Showing {len(shown):,} of {total:,} matching sectors.'
    elif operation == 'path':
        start, end = answer['from'], answer['to']
        if answer['found']:
            hops = answer['hops']
            unit = 'hop' if hops == 1 else 'hops'
            route = ' → '.join(map(str, answer['route']))
            text = f'Sector {end} is {hops:,} {unit} from sector {start} on the recorded route. {route}.'
        else:
            text = f'The saved database has no recorded route from sector {start} to sector {end}.'
    elif answer.get('entity') == 'fighters' and 'ownership' in plan:
        text = fighter_sectors_text(plan, answer)
    elif plan.get('aggregate') == 'grid_count':
        text = (f"The saved grid marks {result['marked']:,} sectors as FIGSEC=1. "
                f"The other {result['unmarked']:,} sectors lack that value.")
    elif plan.get('aggregate') == 'count' and isinstance(result, int):
        text = count_text(plan, answer['entity'], result)
    elif isinstance(result, list):
        text = rows_text(plan, answer, result)
    else:
        text = display(result) if isinstance(result, (int, float, dict)) else json.dumps(result, ensure_ascii=False)
    if saved:
        text += f"\nSaved {saved['count']} sectors to {saved['path']}"
    return text
