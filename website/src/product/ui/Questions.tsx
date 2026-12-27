import { Accordion } from '@base-ui/react/accordion';
import { questions } from '../domain/product';

export const Questions = () => (
  <section id="questions" className="grid gap-10 lg:grid-cols-[1fr_1.6fr]">
    <h2 className="text-title font-bold">Questions</h2>
    <Accordion.Root hiddenUntilFound multiple className="border-t-2 border-line">
      {questions.map(({ question, answer }) => (
        <Accordion.Item key={question} className="border-b-2 border-line">
          <Accordion.Header>
            <Accordion.Trigger className="group flex w-full cursor-pointer items-center justify-between gap-6 py-5 text-left text-name font-semibold hover:text-sun-warm">
              {question}
              <svg viewBox="0 0 28 28" className="size-7 shrink-0 overflow-hidden" aria-hidden="true">
                <circle cx="14" cy="13" r="8" className="fill-sun transition-transform duration-400 ease-settle group-data-panel-open:translate-y-4" />
                <path d="M0 21h28v7H0z" className="fill-night" /><path d="M2 22.500h24" stroke="currentColor" strokeWidth="3" strokeLinecap="round" />
              </svg>
            </Accordion.Trigger>
          </Accordion.Header>
          <Accordion.Panel className="h-(--accordion-panel-height) overflow-hidden transition-[height] duration-300 ease-settle data-ending-style:h-0 data-starting-style:h-0">
            <p className="max-w-[62ch] pb-6 text-haze">{answer}</p>
          </Accordion.Panel>
        </Accordion.Item>
      ))}
    </Accordion.Root>
  </section>
);
