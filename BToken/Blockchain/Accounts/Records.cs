using LiteDB;


namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  partial class DatabaseAccounts
  {
    partial class Segment
    {
      internal class Records<T>
      {
        internal ILiteCollection<T> Stored;
        internal Dictionary<byte[], T> Undo = new(new EqualityComparerByteArray());
        Segment Segment;
        string NameField;
        Func<T, byte[]> GetID;
        Func<T, long> GetValue;
        Func<byte[], T> CreateAbsent;


        internal Records(Segment segment, ILiteCollection<T> stored, string nameField, Func<T, byte[]> getID, Func<T, long> getValue, Func<byte[], T> createAbsent)
        {
          Segment = segment;
          Stored = stored;
          NameField = nameField;
          GetID = getID;
          GetValue = getValue;
          CreateAbsent = createAbsent;
        }

        internal IEnumerable<T> LoadSorted()
        {
          return Stored.Query()
            .Where(Segment.QueryRange(NAME_FIELD_ID))
            .OrderBy(NAME_FIELD_ID)
            .ToEnumerable();
        }

        void RecordUndo(byte[] iD)
        {
          if (!Undo.ContainsKey(iD))
            Undo.Add(iD, Stored.FindById(iD) ?? CreateAbsent(iD));
        }

        internal void Write(T record)
        {
          RecordUndo(GetID(record));
          Stored.Upsert(record);
        }

        internal void Delete(byte[] iD)
        {
          RecordUndo(iD);
          Stored.Delete(iD);
        }

        internal void Create(T record)
        {
          if (Stored.FindById(GetID(record)) != null)
            throw new ProtocolException($"Record {GetID(record).ToHexString()} already exists.");

          Write(record);
        }

        internal BsonDocument CreateDocumentUndo(T record, int height, bool isSweep)
        {
          return new BsonDocument
          {
            [NAME_FIELD_HEIGHT] = height,
            [NAME_FIELD_IS_SWEEP] = isSweep,
            [NAME_FIELD_ID_RECORD] = GetID(record),
            [NameField] = Segment.Mapper.ToDocument(record)
          };
        }

        IEnumerable<(byte[] iD, T record)> LoadUndo(IEnumerable<BsonDocument> documents)
        {
          return documents
            .Where(d => d.ContainsKey(NameField))
            .Select(d => (d[NAME_FIELD_ID_RECORD].AsBinary, Segment.Mapper.ToObject<T>(d[NameField].AsDocument)));
        }

        internal int RollBack(IEnumerable<BsonDocument> documentsUndo)
        {
          int changeCountRecords = 0;

          foreach ((byte[] iD, T record) in LoadUndo(documentsUndo))
          {
            bool isRecordStored = Stored.FindById(iD) != null;

            if (GetValue(record) > 0)
            {
              if (!isRecordStored)
                changeCountRecords += 1;

              Stored.Upsert(record);
            }
            else if (isRecordStored)
            {
              changeCountRecords -= 1;
              Stored.Delete(iD);
            }
          }

          return changeCountRecords;
        }

        internal IEnumerable<T> LoadAtHeight(IEnumerable<BsonDocument> documentsUndo)
        {
          Dictionary<byte[], T> recordsAtHeight = new(new EqualityComparerByteArray());

          foreach ((byte[] iD, T record) in LoadUndo(documentsUndo))
            recordsAtHeight[iD] = record;

          List<T> recordsUndoExisting = recordsAtHeight.Values
            .Where(r => GetValue(r) > 0)
            .OrderBy(GetID, ComparerID)
            .ToList();

          int i = 0;

          foreach (T record in LoadSorted().Where(r => !recordsAtHeight.ContainsKey(GetID(r))))
          {
            for (; i < recordsUndoExisting.Count && ComparerID.Compare(GetID(recordsUndoExisting[i]), GetID(record)) < 0; i += 1)
              yield return recordsUndoExisting[i];

            yield return record;
          }

          for (; i < recordsUndoExisting.Count; i += 1)
            yield return recordsUndoExisting[i];
        }
      }
    }
  }
}
