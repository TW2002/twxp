"""Closed vocabulary for model-generated plans, shared by decoding and validation."""
from __future__ import annotations

import re
from typing import Any

from .executor import ALLOWED_OPS
from .schema import ROOTS, fields_for, valid_field


def _object(properties: dict, *required: str) -> dict:
    return {'type': 'object', 'properties': properties, 'required': list(required),
            'additionalProperties': False}


def _array(items: dict) -> dict:
    return {'type': 'array', 'items': items}


def _enum(*values: Any) -> dict:
    return {'enum': list(values)}


def _columns(entity: str, question: str) -> list[str]:
    schema = fields_for(entity)
    columns = {field for field in schema if '[]' not in field and '*' not in field}
    # Concrete indexed and variable paths are available when the question names them.
    columns.update(field for field in re.findall(r'\b\w+(?:\.\w+)+\b', question)
                   if valid_field(field, schema))
    return sorted(columns)


def _filters(columns: list[str]) -> dict:
    scalar = {'anyOf': [{'type': kind} for kind in ('number', 'string', 'boolean', 'null')]}
    return _array(_object({
        'field': _enum(*columns),
        'op': _enum(*sorted(ALLOWED_OPS)),
        'value': {'anyOf': [scalar, _array(scalar)]},
    }, 'field'))


def plan_schema(game: str, question: str) -> dict:
    integer = {'type': 'integer'}
    string = {'type': 'string'}
    common = {'v': _enum(1), 'op': _enum('query'), 'game': _enum(game)}
    neighbor = _object({
        'direction': _enum('out', 'in', 'either'),
        'where': _filters(_columns('sectors', question)),
        'min': integer, 'max': integer,
    }, 'direction')
    branches = []
    for entity in ROOTS:
        columns = _columns(entity, question)
        output = _enum(*columns, 'list_order', 'matching_neighbor_count')
        sort_item = {'anyOf': [
            output, _object({'field': output, 'direction': _enum('asc', 'desc')}, 'field'),
        ]}
        properties = {
            **common, 'entity': _enum(entity), 'where': _filters(columns),
            'select': _array(output), 'sort': _array(sort_item),
            'aggregate': _enum('rows', 'count', 'sum', 'group_count'),
            'aggregate_field': output, 'group_by': output,
            'offset': integer, 'limit': integer, 'distinct': {'type': 'boolean'},
            'source_list': string, 'list_match': _enum('sector', 'deepest', 'door'),
            'neighbor': neighbor,
        }
        if entity == 'fighters':
            properties['ownership'] = _enum('any', 'mine', 'personal', 'corp')
        branches.append(_object(properties, 'op', 'entity'))
    destination = {'anyOf': [integer, string]}
    branches.extend([
        _object({**common, 'op': _enum('path'), 'from': destination, 'to': destination}, 'op', 'from', 'to'),
        _object({**common, 'op': _enum('unsupported'), 'reason': string}, 'op'),
    ])
    return {'anyOf': branches}


def matches_schema(value: Any, schema: dict) -> bool:
    """Validate the small schema vocabulary emitted above, even if a provider ignores it."""
    if 'anyOf' in schema:
        return any(matches_schema(value, branch) for branch in schema['anyOf'])
    if 'enum' in schema:
        return any(type(value) is type(choice) and value == choice for choice in schema['enum'])
    kind = schema.get('type')
    if kind == 'object':
        fields = schema['properties']
        return (isinstance(value, dict) and all(key in value for key in schema['required'])
                and all(key in fields and matches_schema(item, fields[key]) for key, item in value.items()))
    if kind == 'array':
        return isinstance(value, list) and all(matches_schema(item, schema['items']) for item in value)
    if kind == 'number':
        return type(value) in (int, float)
    if kind == 'null':
        return value is None
    return kind is None or type(value) is {'integer': int, 'string': str, 'boolean': bool}[kind]
