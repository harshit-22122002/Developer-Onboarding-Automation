import { Icon } from '../icons'
import { PASSWORD_RULES } from '../validation'

export function PasswordRules({ password }: { password: string }) {
  return (
    <ul className="rules" aria-label="Password requirements">
      {PASSWORD_RULES.map(([label, test]) => {
        const met = test(password)
        return (
          <li key={label} className={met ? 'met' : ''}>
            <Icon name={met ? 'check' : 'close'} small />
            {label}
          </li>
        )
      })}
    </ul>
  )
}
