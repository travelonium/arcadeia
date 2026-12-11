import classNames from 'classnames';

/** The class names of a part, which may be told by its state. */
export function resolveClassName(className, state) {
    return typeof className === 'function' ? className(state) : className;
}

/** Joins the class names of the skin, which are plain ones and need no merging. */
export const cn = classNames;
