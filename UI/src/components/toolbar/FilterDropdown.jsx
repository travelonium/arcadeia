/*
 *  Copyright © 2024 Travelonium AB
 *
 *  This file is part of Arcadeia.
 *
 *  Arcadeia is free software: you can redistribute it and/or modify
 *  it under the terms of the GNU Affero General Public License as published
 *  by the Free Software Foundation, either version 3 of the License, or
 *  (at your option) any later version.
 *
 *  Arcadeia is distributed in the hope that it will be useful,
 *  but WITHOUT ANY WARRANTY; without even the implied warranty of
 *  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
 *  GNU Affero General Public License for more details.
 *
 *  You should have received a copy of the GNU Affero General Public License
 *  along with Arcadeia. If not, see <https://www.gnu.org/licenses/>.
 *
 */

import cx from 'classnames';
import Dropdown from 'react-bootstrap/Dropdown';
import { FILTERS, FROM, TO, activeFilters, clearFilters } from '../../filters';

/**
 * The menu the files listed are narrowed down by. The filters are kept in the address, so the
 * library lists what they leave and going back undoes them.
 */
export function FilterDropdown({ searchParams, setSearchParams }) {
    const active = activeFilters(searchParams);
    const count = Object.keys(active).length;

    // an option is set by its filter and its own key, and taken back when it's the one set already
    function onSelect(eventKey) {
        setSearchParams((params) => {
            if (eventKey === "clear") return clearFilters(params);
            const [filter, option] = eventKey.split(":");
            if (params.get(filter) === option) params.delete(filter); else params.set(filter, option);
            // the days a file was added from and to give way to an option of when it was added
            if ((filter === "added") && params.has(filter)) {
                params.delete(FROM);
                params.delete(TO);
            }
            return params;
        });
    }

    // a day a file was added from or to is set, or taken back when it's emptied, and it takes the
    // place of the option of when a file was added
    function onDay(name, value) {
        setSearchParams((params) => {
            if (value) params.set(name, value); else params.delete(name);
            if (value) params.delete("added");
            return params;
        });
    }

    const custom = (active.added?.key === "custom") ? active.added : null;

    return (
        <Dropdown className="filter-dropdown d-inline" align="end" autoClose="outside" onSelect={onSelect}>
            <Dropdown.Toggle id="dropdown-filter" className="border-0 shadow-none" variant="outline-secondary" title="Filter">
                <i className={cx("icon bi", count ? "bi-funnel-fill set" : "bi-funnel")}></i>
                <span className="label d-none d-lg-inline">Filter</span>
                {count ? <span className="count">{count}</span> : <></>}
            </Dropdown.Toggle>
            <Dropdown.Menu>
            {
                FILTERS.map((filter) => (
                    <div key={filter.key} role="group" aria-label={filter.label}>
                        <Dropdown.Header>{filter.label}</Dropdown.Header>
                        {
                            filter.options.map((option) => (
                                <Dropdown.Item key={option.key} eventKey={filter.key + ":" + option.key} active={false} aria-checked={active[filter.key] === option} role="menuitemradio">
                                    <span className="d-flex align-items-center"><i className={cx("bi bi-check2 pe-3", { invisible: active[filter.key] !== option })}></i>{option.label}</span>
                                </Dropdown.Item>
                            ))
                        }
                        {
                            (filter.key === "added") ?
                            <div className="custom-range px-3 pt-1 pb-2">
                                <label className="d-flex align-items-center">
                                    <i className={cx("bi bi-check2 pe-3", { invisible: !custom?.from })}></i>
                                    <span className="caption">From</span>
                                    <input type="date" className="form-control form-control-sm" aria-label="Added from" value={custom?.from ?? ""} max={custom?.to || undefined} onChange={(event) => onDay(FROM, event.target.value)} />
                                </label>
                                <label className="d-flex align-items-center">
                                    <i className={cx("bi bi-check2 pe-3", { invisible: !custom?.to })}></i>
                                    <span className="caption">To</span>
                                    <input type="date" className="form-control form-control-sm" aria-label="Added to" value={custom?.to ?? ""} min={custom?.from || undefined} onChange={(event) => onDay(TO, event.target.value)} />
                                </label>
                            </div>
                            : <></>
                        }
                    </div>
                ))
            }
                <Dropdown.Divider />
                <Dropdown.Item eventKey="clear" active={false} disabled={!count}>
                    <span className="d-flex align-items-center"><i className="bi bi-x-lg pe-3"></i>Clear Filters</span>
                </Dropdown.Item>
            </Dropdown.Menu>
        </Dropdown>
    );
}
