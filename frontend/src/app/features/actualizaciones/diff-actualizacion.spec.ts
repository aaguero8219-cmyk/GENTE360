import { filasDiff } from './diff-actualizacion';

describe('filasDiff', () => {
  it('Etiquetas_con_acentos_correctos', () => {
    const f = filasDiff({ tipoIdentificacion: 'Dimex', numeroIdentificacion: '123' }, {});
    expect(f.map(x => x.campo)).toEqual(['Tipo de identificaci\u00f3n', 'N\u00famero de identificaci\u00f3n']);
  });

  it('Sin_valor_previo_muestra_raya', () => {
    const f = filasDiff({ nombre: 'Anita' }, {});
    expect(f[0].anterior).toBe('\u2014');
    expect(f[0].propuesto).toBe('Anita');
  });

  it('Con_valor_previo_lo_muestra', () => {
    const f = filasDiff({ nombre: 'Anita' }, { nombre: 'Ana' });
    expect(f[0].anterior).toBe('Ana');
  });

  it('Lista_vacia_se_muestra_como_vacio', () => {
    const f = filasDiff({ beneficiarios: [] }, {});
    expect(f[0].propuesto).toBe('(vac\u00edo)');
    expect(f[0].anterior).toBe('\u2014');
  });
});
